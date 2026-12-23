using System.Text.Json;
using Mediator;
using Ardalis.Result;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using soft.square.net.WebApi.Contracts.Live;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ModerationAggregate;
using soft.square.net.WebApi.Modules.Chat.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Calls;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;
using soft.square.net.WebApi.Modules.Chat.UseCases.Moderation;

namespace soft.square.net.WebApi.Modules.Chat.IntegrationTests.Data;

/// <summary>T8: colleagues added to the call of an external pair, across two real tenant databases (acme hosts: its id is the smaller).</summary>
public sealed class CallGuestsFlow : IDisposable
{
    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private const string Pair = "pairg1";
    private readonly ChatDatabase _database = new();
    private readonly Clock _clock = new(new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero));
    private readonly ChatOptions _options = new() { SfuUrl = "wss://sfu.example", SfuApiKey = "key1", SfuApiSecret = "placeholder-secret" };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private static IAccessScopes As(string user)
    {
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns(user);
        return access;
    }

    private static ITenantContext Tenant(string id)
    {
        var tenant = Substitute.For<ITenantContext>();
        tenant.TenantId.Returns(id);
        return tenant;
    }

    private static ChatNames Names()
    {
        var users = Substitute.For<IUserNames>();
        users.ResolveAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<IReadOnlyCollection<string>>().Where(i => i != "ghost").Select(i => new UserDisplayName(i, "Name " + i)).ToList());
        return new ChatNames(users);
    }

    private ChatLive Live => new(new ServiceCollection().BuildServiceProvider());

    private static JsonElement Claims(string jwt) => JsonDocument.Parse(LiveKit.Base64Url.Decode(jwt.Split('.')[1])).RootElement;

    private async Task<(int Acme, int Globex)> SeedPairAsync()
    {
        int acme, globex;
        foreach (var (tenant, local, peerTenant, peerUser) in new[] { ("acme", "a", "globex", "g1"), ("globex", "g1", "acme", "a") })
        {
            await using var context = _database.For(tenant);
            var chat = Conversation.StartExternal(local, Pair, peerTenant, peerUser, "Peer", _clock.GetUtcNow());
            await new EfRepository<Conversation>(context).AddAsync(chat, Ct);
            var policy = new ExternalPolicy();
            policy.Set(true, ExternalMode.Open, null, allowCalls: false, allowGroupCalls: true);
            await new EfRepository<ExternalPolicy>(context).AddAsync(policy, Ct);
        }
        await using (var context = _database.For("acme")) acme = (await new EfRepository<Conversation>(context).ListAsync(Ct)).Single().Id;
        await using (var context = _database.For("globex")) globex = (await new EfRepository<Conversation>(context).ListAsync(Ct)).Single().Id;
        return (acme, globex);
    }

    /// <summary>Plays the module's door: the command runs in the other tenant's own database.</summary>
    private IExternalPeers Door()
    {
        var peers = Substitute.For<IExternalPeers>();
        peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<Result>>>(), Arg.Any<CancellationToken>())
            .Returns(call => RunPlainAsync(call.ArgAt<string>(0), call.ArgAt<ICommand<Result<Result>>>(1)));
        peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<RoomDto>>>(), Arg.Any<CancellationToken>())
            .Returns(call => RunRoomAsync(call.ArgAt<string>(0), call.ArgAt<ICommand<Result<RoomDto>>>(1)));
        return peers;
    }

    private async Task<Result<Result>> RunPlainAsync(string tenant, ICommand<Result<Result>> command)
    {
        await using var context = _database.For(tenant);
        var chats = new EfRepository<Conversation>(context);
        var guests = new EfRepository<ExternalCallGuest>(context);
        switch (command)
        {
            case ProposeCallGuestsCommand propose:
                return await new ProposeCallGuestsHandler(chats, guests, new EfRepository<ExternalPolicy>(context), new EfRepository<ExternalBlock>(context), Live, _clock).Handle(propose, Ct);
            case ReceiveCallGuestAnswerCommand answer:
                return await new ReceiveCallGuestAnswerHandler(chats, guests, Live, _clock).Handle(answer, Ct);
            case ReceiveCallGuestRemovedCommand removed:
                return await new ReceiveCallGuestRemovedHandler(chats, guests, Live, _clock).Handle(removed, Ct);
            default:
                throw new InvalidOperationException(command.GetType().Name);
        }
    }

    private async Task<Result<RoomDto>> RunRoomAsync(string tenant, ICommand<Result<RoomDto>> command)
    {
        await using var context = _database.For(tenant);
        var request = (RequestExternalRoomTokenCommand)command;
        return await new RequestExternalRoomTokenHandler(new EfRepository<Conversation>(context), new EfRepository<ExternalPolicy>(context), new EfRepository<ExternalBlock>(context),
            Tenant(tenant), Options.Create(_options), _clock, new EfRepository<ExternalCallGuest>(context)).Handle(request, Ct);
    }

    private AuditWriter Audit(ChatDbContext context, string user) => new(new EfRepository<AuditEntry>(context), As(user), _clock);

    private async Task<IReadOnlyList<(string Action, string Actor, string Target)>> AuditOfAsync(string tenant)
    {
        await using var context = _database.For(tenant);
        return [.. (await new EfRepository<AuditEntry>(context).ListAsync(Ct)).OrderBy(a => a.Id).Select(a => (a.Action, a.ActorId, a.Target))];
    }

    private async Task<Result<IReadOnlyList<CallGuestDto>>> AddAsync(string tenant, string user, int chat, params string[] colleagues)
    {
        await using var context = _database.For(tenant);
        return await new AddCallGuestsHandler(new EfRepository<Conversation>(context), new EfRepository<ExternalCallGuest>(context), new EfRepository<ExternalPolicy>(context),
            new EfRepository<ExternalBlock>(context), Door(), Tenant(tenant), As(user), Names(), _clock, Audit(context, user)).Handle(new AddCallGuestsCommand(chat, colleagues), Ct);
    }

    private async Task<Result<CallGuestDto>> AnswerAsync(string tenant, string user, int guestId, bool accept)
    {
        await using var context = _database.For(tenant);
        return await new AnswerCallGuestHandler(new EfRepository<Conversation>(context), new EfRepository<ExternalCallGuest>(context), Door(), Tenant(tenant), As(user), _clock, Audit(context, user))
            .Handle(new AnswerCallGuestCommand(guestId, accept), Ct);
    }

    private async Task<Result<CallGuestDto>> RemoveAsync(string tenant, string user, int guestId)
    {
        await using var context = _database.For(tenant);
        return await new RemoveCallGuestHandler(new EfRepository<Conversation>(context), new EfRepository<ExternalCallGuest>(context), Door(), Tenant(tenant), As(user), Live, _clock, Audit(context, user))
            .Handle(new RemoveCallGuestCommand(guestId), Ct);
    }

    private async Task<IReadOnlyList<CallGuestDto>> ListAsync(string tenant, string user, int chat)
    {
        await using var context = _database.For(tenant);
        return (await new ListCallGuestsHandler(new EfRepository<Conversation>(context), new EfRepository<ExternalCallGuest>(context), As(user)).Handle(new ListCallGuestsQuery(chat), Ct)).Value;
    }

    private async Task<Result<RoomDto>> JoinAsync(string tenant, string user)
    {
        await using var context = _database.For(tenant);
        return await new JoinCallGuestRoomHandler(new EfRepository<ExternalCallGuest>(context), new EfRepository<Conversation>(context), new EfRepository<ExternalPolicy>(context),
            Door(), Tenant(tenant), As(user), Names(), Options.Create(_options), _clock, null, new EfRepository<ExternalBlock>(context)).Handle(new JoinCallGuestRoomCommand(Pair, "audio"), Ct);
    }

    [Fact]
    public async Task AColleagueJoinsOnlyAfterTheOtherPairMemberAccepted()
    {
        var (acmeChat, globexChat) = await SeedPairAsync();

        // globex's pair member proposes a colleague: it is pending on both sides, and nobody can join yet
        var added = await AddAsync("globex", "g1", globexChat, "g2");
        added.IsSuccess.ShouldBeTrue();
        added.Value.Single().ShouldBe(new CallGuestDto(added.Value.Single().Id, "outgoing", "Name g2", "pending"));
        (await JoinAsync("globex", "g2")).Status.ShouldBe(ResultStatus.NotFound);

        // acme's pair member sees the proposal and accepts it; acme can list it, a stranger cannot answer it
        int incoming;
        await using (var context = _database.For("acme"))
        {
            var list = await new ListCallGuestsHandler(new EfRepository<Conversation>(context), new EfRepository<ExternalCallGuest>(context), As("a")).Handle(new ListCallGuestsQuery(acmeChat), Ct);
            var row = list.Value.Single();
            (row.Direction, row.Name, row.Status).ShouldBe(("incoming", "Name g2", "pending"));
            incoming = row.Id;
        }
        (await AnswerAsync("acme", "someone-else", incoming, true)).Status.ShouldBe(ResultStatus.NotFound);
        (await AnswerAsync("acme", "a", incoming, true)).Value.Status.ShouldBe("accepted");
        (await AnswerAsync("acme", "a", incoming, false)).Status.ShouldBe(ResultStatus.Conflict);

        // globex heard the answer; the colleague sees the call and gets a token from the host (acme), without admin rights
        await using (var context = _database.For("globex"))
        {
            var invitations = await new ListCallInvitationsHandler(new EfRepository<ExternalCallGuest>(context), new EfRepository<Conversation>(context), As("g2")).Handle(new ListCallInvitationsQuery(), Ct);
            invitations.Value.Single().PairId.ShouldBe(Pair);
        }
        var room = await JoinAsync("globex", "g2");
        room.IsSuccess.ShouldBeTrue();
        room.Value.Room.ShouldBe("chatx-acme-" + Pair);
        var claims = Claims(room.Value.Token);
        claims.GetProperty("sub").GetString().ShouldBe("globex:g2");
        claims.GetProperty("video").GetProperty("roomAdmin").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task EveryProposalAnswerAndRemovalIsAuditedInTheOrganisationWhereItWasDone()
    {
        var (acmeChat, globexChat) = await SeedPairAsync();
        await AddAsync("globex", "g1", globexChat, "g2", "g3");
        var incoming = await ListAsync("acme", "a", acmeChat);
        (await AnswerAsync("acme", "a", incoming.Single(g => g.Name == "Name g2").Id, true)).IsSuccess.ShouldBeTrue();
        (await AnswerAsync("acme", "a", incoming.Single(g => g.Name == "Name g3").Id, false)).IsSuccess.ShouldBeTrue();
        (await RemoveAsync("acme", "a", incoming.Single(g => g.Name == "Name g2").Id)).IsSuccess.ShouldBeTrue();

        // a refused answer writes nothing
        (await AnswerAsync("acme", "someone-else", incoming[0].Id, true)).IsSuccess.ShouldBeFalse();

        var globex = await AuditOfAsync("globex");
        globex.Select(a => (a.Action, a.Actor)).ShouldBe([("callguest.propose", "g1"), ("callguest.propose", "g1")]);
        globex.Select(a => a.Target.Split(' ')[^1]).ShouldBe(["colleague:g2", "colleague:g3"]);

        var acme = await AuditOfAsync("acme");
        acme.Select(a => (a.Action, a.Actor)).ShouldBe([("callguest.accept", "a"), ("callguest.decline", "a"), ("callguest.remove", "a")]);
        acme.Select(a => a.Target.Split(' ')[^1]).ShouldBe(["colleague:g2", "colleague:g3", "colleague:g2"]);
    }

    [Fact]
    public async Task AColleagueWhoBlockedTheOtherOrganisationsPersonIsNeitherInvitedNorGivenAToken()
    {
        var (acmeChat, globexChat) = await SeedPairAsync();
        await AddAsync("globex", "g1", globexChat, "g2");
        var incoming = (await ListAsync("acme", "a", acmeChat)).Single().Id;
        (await AnswerAsync("acme", "a", incoming, true)).IsSuccess.ShouldBeTrue();
        (await JoinAsync("globex", "g2")).IsSuccess.ShouldBeTrue();

        // g2 blocks acme's pair member: their own block list counts, although the pair members agreed
        await using (var context = _database.For("globex"))
            await new EfRepository<ExternalBlock>(context).AddAsync(new ExternalBlock("g2", "acme", "a", DateTimeOffset.UtcNow), Ct);
        (await JoinAsync("globex", "g2")).Status.ShouldBe(ResultStatus.Forbidden);
        await using (var context = _database.For("globex"))
        {
            var invitations = await new ListCallInvitationsHandler(new EfRepository<ExternalCallGuest>(context), new EfRepository<Conversation>(context), As("g2"), new EfRepository<ExternalBlock>(context))
                .Handle(new ListCallInvitationsQuery(), Ct);
            invitations.Value.ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task EitherPairMemberCanTakeAColleagueOutAndTheyGetNoNewToken()
    {
        var (acmeChat, globexChat) = await SeedPairAsync();
        await AddAsync("globex", "g1", globexChat, "g2", "g3");
        var incoming = (await ListAsync("acme", "a", acmeChat)).Single(g => g.Name == "Name g2").Id;
        (await AnswerAsync("acme", "a", incoming, true)).IsSuccess.ShouldBeTrue();
        (await JoinAsync("globex", "g2")).IsSuccess.ShouldBeTrue();

        // acme's pair member takes the colleague out: both sides close the row, and the colleague gets no token any more
        (await RemoveAsync("acme", "someone-else", incoming)).Status.ShouldBe(ResultStatus.NotFound);
        (await RemoveAsync("acme", "a", incoming)).Value.Status.ShouldBe("removed");
        (await JoinAsync("globex", "g2")).Status.ShouldBe(ResultStatus.NotFound);
        (await ListAsync("globex", "g1", globexChat)).Single(g => g.Name == "Name g2").Status.ShouldBe("removed");
        (await RemoveAsync("acme", "a", incoming)).Status.ShouldBe(ResultStatus.Conflict);

        // globex's pair member withdraws the colleague still waiting
        var waiting = (await ListAsync("globex", "g1", globexChat)).Single(g => g.Name == "Name g3").Id;
        (await RemoveAsync("globex", "g1", waiting)).Value.Status.ShouldBe("removed");
        (await ListAsync("acme", "a", acmeChat)).Single(g => g.Name == "Name g3").Status.ShouldBe("removed");
        (await AnswerAsync("acme", "a", (await ListAsync("acme", "a", acmeChat)).Single(g => g.Name == "Name g3").Id, true)).Status.ShouldBe(ResultStatus.Conflict);

        // a removed colleague can be proposed again, and the limit counts only people who are in or waiting
        (await AddAsync("globex", "g1", globexChat, "g2")).IsSuccess.ShouldBeTrue();

        // acme can also revoke a colleague of its own that globex accepted
        await AddAsync("acme", "a", acmeChat, "a2");
        var theirs = (await ListAsync("globex", "g1", globexChat)).Single(g => g.Name == "Name a2").Id;
        await AnswerAsync("globex", "g1", theirs, true);
        var ours = (await ListAsync("acme", "a", acmeChat)).Single(g => g.Name == "Name a2").Id;
        (await RemoveAsync("acme", "a", ours)).Value.Status.ShouldBe("removed");
        (await ListAsync("globex", "g1", globexChat)).Single(g => g.Name == "Name a2").Status.ShouldBe("removed");
    }

    [Fact]
    public async Task ADeclinedOrNeverProposedColleagueGetsNoToken()
    {
        var (_, globexChat) = await SeedPairAsync();
        var added = await AddAsync("globex", "g1", globexChat, "g3");
        int incoming;
        await using (var context = _database.For("acme"))
            incoming = (await new EfRepository<ExternalCallGuest>(context).ListAsync(Ct)).Single().Id;
        (await AnswerAsync("acme", "a", incoming, false)).Value.Status.ShouldBe("declined");

        (await JoinAsync("globex", "g3")).Status.ShouldBe(ResultStatus.NotFound);
        // asking the host straight away does not work either: the host knows no accepted colleague g3, nor g9
        foreach (var user in new[] { "g3", "g9" })
        {
            var asked = await RunRoomAsync("acme", new RequestExternalRoomTokenCommand(Pair, "globex", user, "X", "audio"));
            asked.Status.ShouldBe(ResultStatus.NotFound);
        }
        added.IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task OnlyThePairMemberProposesAndOnlyRealColleaguesWithinTheLimits()
    {
        var (_, globexChat) = await SeedPairAsync();

        (await AddAsync("globex", "g2", globexChat, "g3")).Status.ShouldBe(ResultStatus.NotFound);          // not the pair member
        (await AddAsync("globex", "g1", globexChat, "ghost")).Status.ShouldBe(ResultStatus.Invalid);       // not found in the organisation
        (await AddAsync("globex", "g1", globexChat, "g1")).Status.ShouldBe(ResultStatus.Invalid);          // oneself
        (await AddAsync("globex", "g1", globexChat, "c1", "c2", "c3", "c4", "c5", "c6")).Status.ShouldBe(ResultStatus.Invalid); // 5 at a time
        (await AddAsync("globex", "g1", globexChat, "c1", "c2", "c3", "c4", "c5")).IsSuccess.ShouldBeTrue();
        (await AddAsync("globex", "g1", globexChat, "c1")).Status.ShouldBe(ResultStatus.Invalid);          // already proposed
        (await AddAsync("globex", "g1", globexChat, "d1", "d2", "d3", "d4", "d5")).IsSuccess.ShouldBeTrue();
        (await AddAsync("globex", "g1", globexChat, "e1")).Status.ShouldBe(ResultStatus.Conflict);         // 10 per call
    }

    [Fact]
    public async Task ProposalsNeedBothOrganisationsToAllowGroupCalls()
    {
        var (_, globexChat) = await SeedPairAsync();
        await using (var context = _database.For("acme"))
        {
            var policies = new EfRepository<ExternalPolicy>(context);
            var policy = (await policies.ListAsync(Ct)).Single();
            policy.Set(true, ExternalMode.Open, null, allowCalls: false, allowGroupCalls: false);
            await policies.UpdateAsync(policy, Ct);
        }

        var added = await AddAsync("globex", "g1", globexChat, "g2");

        added.IsSuccess.ShouldBeFalse(); // acme refuses at the door, so nothing is kept on globex's side either
        await using var globex = _database.For("globex");
        (await new EfRepository<ExternalCallGuest>(globex).ListAsync(Ct)).ShouldBeEmpty();
    }
}
