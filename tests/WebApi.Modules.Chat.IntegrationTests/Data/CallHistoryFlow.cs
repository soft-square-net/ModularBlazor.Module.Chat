using Mediator;
using Ardalis.Result;
using NSubstitute;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Chat.Core.CallAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Calls;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;

namespace soft.square.net.WebApi.Modules.Chat.IntegrationTests.Data;

/// <summary>T8: the history of a call across organisations. The host (acme, the smaller id) sees the webhook and hands the finished call to globex.</summary>
public sealed class CallHistoryFlow : IDisposable
{
    private const string Pair = "pairh1";
    private static readonly DateTimeOffset T0 = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private readonly ChatDatabase _database = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private static ITenantContext Tenant(string id)
    {
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns(id);
        return tenant;
    }

    private async Task<(int Acme, int Globex)> SeedAsync()
    {
        foreach (var (tenant, local, peerTenant, peerUser) in new[] { ("acme", "a", "globex", "g1"), ("globex", "g1", "acme", "a") })
        {
            await using var context = _database.For(tenant);
            await new EfRepository<Conversation>(context).AddAsync(Conversation.StartExternal(local, Pair, peerTenant, peerUser, "Peer", T0), Ct);
        }
        await using var a = _database.For("acme");
        await using var g = _database.For("globex");
        return ((await new EfRepository<Conversation>(a).ListAsync(Ct)).Single().Id, (await new EfRepository<Conversation>(g).ListAsync(Ct)).Single().Id);
    }

    private IExternalPeers Door()
    {
        var peers = Substitute.For<IExternalPeers>();
        peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<Result>>>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            await using var context = _database.For(call.ArgAt<string>(0));
            var receive = (ReceiveExternalCallRecordCommand)call.ArgAt<ICommand<Result<Result>>>(1);
            return (Result<Result>)await new ReceiveExternalCallRecordHandler(new EfRepository<Conversation>(context), new EfRepository<PairCallRecord>(context), Tenant(call.ArgAt<string>(0))).Handle(receive, Ct);
        });
        return peers;
    }

    private async Task<Result> EventAsync(string tenant, string name, string? identity, string? who, int inRoom, int minute, IExternalPeers? peers = null)
    {
        await using var context = _database.For(tenant);
        return await new RecordPairCallEventHandler(new EfRepository<Conversation>(context), new EfRepository<PairCallRecord>(context), Tenant(tenant), peers)
            .Handle(new RecordPairCallEventCommand(name, Pair, identity, who, inRoom, T0.AddMinutes(minute)), Ct);
    }

    private async Task<IReadOnlyList<CallDto>> HistoryAsync(string tenant, string user, int chat)
    {
        await using var context = _database.For(tenant);
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns(user);
        var users = Substitute.For<IUserNames>();
        var result = await new ListCallsHandler(new EfRepository<Conversation>(context), new EfRepository<CallRecord>(context), access, new ChatNames(users), new EfRepository<PairCallRecord>(context))
            .Handle(new ListCallsQuery(chat), Ct);
        result.IsSuccess.ShouldBeTrue();
        return result.Value;
    }

    [Fact]
    public async Task BothOrganisationsKeepTheCallOnceItEnds()
    {
        var (acme, globex) = await SeedAsync();
        var door = Door();

        (await EventAsync("acme", "room_started", null, null, 0, 0, door)).IsSuccess.ShouldBeTrue();
        await EventAsync("acme", "participant_joined", "acme:a", "Ann", 1, 1, door);
        await EventAsync("acme", "participant_joined", "globex:g1", "Gus", 2, 2, door);
        (await HistoryAsync("globex", "g1", globex)).ShouldBeEmpty("the other side hears of the call only when it ends");
        await EventAsync("acme", "participant_left", "acme:a", null, 1, 5, door);
        await EventAsync("acme", "participant_left", "globex:g1", null, 0, 6, door);
        await EventAsync("acme", "room_finished", null, null, 0, 6, door);

        var mine = (await HistoryAsync("acme", "a", acme)).Single();
        mine.StartedByName.ShouldBe("Ann");
        mine.Peak.ShouldBe(2);
        mine.EndedAt.ShouldBe(T0.AddMinutes(6));
        var theirs = (await HistoryAsync("globex", "g1", globex)).Single();
        theirs.StartedByName.ShouldBe("Ann");
        theirs.StartedBy.ShouldBe("acme:a");
        theirs.Peak.ShouldBe(2);
        theirs.StartedAt.ShouldBe(T0);
        theirs.EndedAt.ShouldBe(T0.AddMinutes(6));
    }

    [Fact]
    public async Task OnlyTheHostRecordsAndOnlyTheHostMayHandAnOverACall()
    {
        var (_, globex) = await SeedAsync();
        // The guest side never records the room's events itself.
        (await EventAsync("globex", "participant_joined", "globex:g1", "Gus", 1, 1)).Status.ShouldBe(ResultStatus.NotFound);
        (await HistoryAsync("globex", "g1", globex)).ShouldBeEmpty();

        // A report from the wrong tenant, for an unknown chat, or for a call still running is refused.
        await using var context = _database.For("globex");
        var handler = new ReceiveExternalCallRecordHandler(new EfRepository<Conversation>(context), new EfRepository<PairCallRecord>(context), Tenant("globex"));
        (await handler.Handle(new ReceiveExternalCallRecordCommand(Pair, "initech", "initech:x", "X", T0, T0.AddMinutes(2), 2), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        (await handler.Handle(new ReceiveExternalCallRecordCommand("nopair", "acme", "acme:a", "A", T0, T0.AddMinutes(2), 2), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        (await handler.Handle(new ReceiveExternalCallRecordCommand(Pair, "acme", "acme:a", "A", T0, null, 2), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        (await HistoryAsync("globex", "g1", globex)).ShouldBeEmpty();
    }

    [Fact]
    public async Task ACallHandedOverTwiceIsKeptOnceAndAnUnreachableOtherSideDoesNotBreakTheHost()
    {
        var (acme, globex) = await SeedAsync();
        var send = new ReceiveExternalCallRecordCommand(Pair, "acme", "acme:a", "Ann", T0, T0.AddMinutes(3), 2);
        await using (var context = _database.For("globex"))
        {
            var handler = new ReceiveExternalCallRecordHandler(new EfRepository<Conversation>(context), new EfRepository<PairCallRecord>(context), Tenant("globex"));
            (await handler.Handle(send, Ct)).IsSuccess.ShouldBeTrue();
            (await handler.Handle(send, Ct)).IsSuccess.ShouldBeTrue();
        }
        (await HistoryAsync("globex", "g1", globex)).Count.ShouldBe(1);

        var down = Substitute.For<IExternalPeers>();
        down.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<Result>>>(), Arg.Any<CancellationToken>()).Returns<Task<Result<Result>>>(_ => throw new HttpRequestException("down"));
        await EventAsync("acme", "participant_joined", "acme:a", "Ann", 1, 1, down);
        (await EventAsync("acme", "room_finished", null, null, 0, 4, down)).IsSuccess.ShouldBeTrue();
        (await HistoryAsync("acme", "a", acme)).Single().EndedAt.ShouldBe(T0.AddMinutes(4));
    }

    private async Task<int> RetryAsync(string tenant, IExternalPeers peers, DateTimeOffset now)
    {
        await using var context = _database.For(tenant);
        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(now);
        var result = await new RetryPairCallHandoversHandler(new EfRepository<PairCallRecord>(context), new EfRepository<Conversation>(context), Tenant(tenant), clock, peers)
            .Handle(new RetryPairCallHandoversCommand(), Ct);
        result.IsSuccess.ShouldBeTrue();
        return result.Value;
    }

    [Fact]
    public async Task ACallTheOtherSideMissedBecauseItWasDownIsHandedOverLaterAndOnlyOnce()
    {
        var (acme, globex) = await SeedAsync();
        var down = Substitute.For<IExternalPeers>();
        down.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<Result>>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(Result<Result>.Unavailable("down")));
        await EventAsync("acme", "participant_joined", "acme:a", "Ann", 1, 1, down);
        await EventAsync("acme", "room_finished", null, null, 0, 4, down);
        (await HistoryAsync("globex", "g1", globex)).ShouldBeEmpty();

        (await RetryAsync("acme", down, T0.AddMinutes(10))).ShouldBe(0, "still down: it keeps waiting");
        var door = Door();
        (await RetryAsync("acme", door, T0.AddMinutes(20))).ShouldBe(1);
        (await HistoryAsync("globex", "g1", globex)).Single().EndedAt.ShouldBe(T0.AddMinutes(4));
        (await RetryAsync("acme", door, T0.AddMinutes(30))).ShouldBe(0, "handed over once, then it stops waiting");
        (await HistoryAsync("globex", "g1", globex)).Count.ShouldBe(1);
        (await HistoryAsync("acme", "a", acme)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task ACallThatCannotBeHandedOverForAWeekStopsWaiting()
    {
        await SeedAsync();
        var down = Substitute.For<IExternalPeers>();
        down.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<Result>>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(Result<Result>.Unavailable("down")));
        await EventAsync("acme", "participant_joined", "acme:a", "Ann", 1, 1, down);
        await EventAsync("acme", "room_finished", null, null, 0, 4, down);
        (await RetryAsync("acme", down, T0.AddDays(8))).ShouldBe(0);

        var door = Door();
        (await RetryAsync("acme", door, T0.AddDays(8).AddMinutes(1))).ShouldBe(0, "given up: nothing is sent any more");
    }

    [Fact]
    public void ThePairRoomNameCarriesTheHostSoTheWebhookKnowsWhereToLook()
    {
        var room = LiveKit.PairRoomName("my-org", "0123456789abcdef0123456789abcdef");
        LiveKit.ParsePairRoom(room).ShouldBe(("my-org", "0123456789abcdef0123456789abcdef"));
        LiveKit.ParseRoom(room).ShouldBeNull();
    }
}
