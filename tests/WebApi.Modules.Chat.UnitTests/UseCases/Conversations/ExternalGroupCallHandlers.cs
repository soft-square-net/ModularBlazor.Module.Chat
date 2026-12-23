using System.Text.Json;
using Ardalis.Specification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Mediator;
using soft.square.net.WebApi.Contracts.Live;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.CallAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Calls;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;

namespace soft.square.net.WebApi.Modules.Chat.UnitTests.UseCases.Conversations;

/// <summary>T8: the room of an external chat: who hosts it, who may get a token, and what the token allows.</summary>
public class ExternalGroupCallHandlers
{
    private readonly IReadRepository<Conversation> _chats = Substitute.For<IReadRepository<Conversation>>();
    private readonly IReadRepository<CallRecord> _readCalls = Substitute.For<IReadRepository<CallRecord>>();
    private readonly IReadRepository<ExternalPolicy> _policies = Substitute.For<IReadRepository<ExternalPolicy>>();
    private readonly IReadRepository<ExternalBlock> _blocks = Substitute.For<IReadRepository<ExternalBlock>>();
    private readonly IExternalPeers _peers = Substitute.For<IExternalPeers>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly ILiveNotifier _notifier = Substitute.For<ILiveNotifier>();
    private readonly IUserNames _userNames = Substitute.For<IUserNames>();
    private readonly TestClock _clock = new();
    private readonly ChatOptions _options = new() { SfuUrl = "wss://sfu.example", SfuApiKey = "key1", SfuApiSecret = "placeholder-secret" };
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ExternalGroupCallHandlers()
    {
        _access.UserId.Returns("a");
        _userNames.ResolveAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(ci => ci.Arg<IReadOnlyCollection<string>>().Select(i => new UserDisplayName(i, "Name " + i)).ToList());
        Policy(true, true);
    }

    private void Tenant(string id) => _tenant.TenantId.Returns(id);

    private void Policy(bool groupCalls, bool enabled)
    {
        var policy = new ExternalPolicy();
        policy.Set(enabled, ExternalMode.Open, null, allowCalls: false, allowGroupCalls: groupCalls);
        _policies.FirstOrDefaultAsync(Arg.Any<ISpecification<ExternalPolicy>>(), Arg.Any<CancellationToken>()).Returns(policy);
    }

    private Conversation External(string peerTenant, string peerUser = "z")
    {
        var chat = Conversation.StartExternal("a", "pair", peerTenant, peerUser, "Zed", _clock.Now);
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(chat);
        return chat;
    }

    private JoinRoomHandler Join() =>
        new(_chats, _readCalls, _access, _tenant, new ChatNames(_userNames), new ChatLive(new ServiceCollection().AddSingleton(_notifier).BuildServiceProvider()),
            Options.Create(_options), _clock, _policies, _blocks, _peers);

    private RequestExternalRoomTokenHandler Request() => new(_chats, _policies, _blocks, _tenant, Options.Create(_options), _clock);

    private static JsonElement Claims(string jwt) => JsonDocument.Parse(LiveKit.Base64Url.Decode(jwt.Split('.')[1])).RootElement;

    private static RequestExternalRoomTokenCommand Ask(string fromUser = "z", string fromTenant = "globex", string name = "Zed", string media = "video") =>
        new("pair", fromTenant, fromUser, name, media);

    [Fact]
    public void TheTokenCarriesTheOrganisationOnlyWhenThereIsOne()
    {
        var withOrg = LiveKit.Token(_options, "chatx-acme-p", "globex:z", "Zed", false, _clock.GetUtcNow(), "Globex News");
        Claims(withOrg).GetProperty("metadata").GetString().ShouldBe("{\"org\":\"Globex News\"}");
        Claims(LiveKit.Token(_options, "chatx-acme-p", "globex:z", "Zed", false, _clock.GetUtcNow(), "  ")).TryGetProperty("metadata", out _).ShouldBeFalse();
        Claims(LiveKit.Token(_options, "chat-acme-7", "u", "U", false, _clock.GetUtcNow())).TryGetProperty("metadata", out _).ShouldBeFalse();
        LiveKit.OrganisationOf(null, "acme").ShouldBeNull();
    }

    [Fact]
    public void BothSidesAgreeOnTheHostAndThePairRoomCannotBeReadAsATenantRoom()
    {
        LiveKit.HostTenant("acme", "globex").ShouldBe("acme");
        LiveKit.HostTenant("globex", "acme").ShouldBe("acme");
        LiveKit.PairRoomName("acme", "p1").ShouldBe("chatx-acme-p1");
        LiveKit.ParseRoom(LiveKit.PairRoomName("acme", "p1")).ShouldBeNull();
        LiveKit.ParseRoom(LiveKit.PairRoomName("acme", "p1-7")).ShouldBeNull();
        LiveKit.ParsePairRoom("chatx-my-org-0123456789abcdef0123456789abcdef").ShouldBe(("my-org", "0123456789abcdef0123456789abcdef"));
        LiveKit.ParsePairRoom("chat-acme-7").ShouldBeNull();
        LiveKit.ParsePairRoom("chatx-acme-").ShouldBeNull();
        LiveKit.GuestIdentity("acme", "a").ShouldBe("acme:a");
    }

    [Fact]
    public async Task TheHostsPersonGetsAnAdminTokenForThePairRoomWithoutAskingTheOtherSide()
    {
        Tenant("acme");
        var chat = External("globex");

        var room = (await Join().Handle(new JoinRoomCommand(chat.Id, "video", false), Ct)).Value;

        room.Room.ShouldBe("chatx-acme-pair");
        var claims = Claims(room.Token);
        claims.GetProperty("sub").GetString().ShouldBe("acme:a");
        claims.GetProperty("name").GetString().ShouldBe("Name a");
        claims.GetProperty("video").GetProperty("room").GetString().ShouldBe("chatx-acme-pair");
        claims.GetProperty("video").GetProperty("roomAdmin").GetBoolean().ShouldBeTrue();
        await _peers.DidNotReceiveWithAnyArgs().SendAsync<RoomDto>(default!, default!, default);
    }

    [Fact]
    public async Task TheGuestSideAsksTheHostThroughTheDoorAndPassesOnItsAnswer()
    {
        Tenant("globex");
        var chat = External("acme");
        object? sent = null;
        var given = new RoomDto("wss://sfu.example", "tok", "chatx-acme-pair", 600);
        _peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<RoomDto>>>(), Arg.Any<CancellationToken>())
            .Returns(call => { sent = call.ArgAt<ICommand<Result<RoomDto>>>(1); return Result<RoomDto>.Success(given); });

        var room = (await Join().Handle(new JoinRoomCommand(chat.Id, "audio", false), Ct)).Value;

        room.ShouldBe(given);
        var command = sent.ShouldBeOfType<RequestExternalRoomTokenCommand>();
        (command.PairId, command.FromTenant, command.FromUser, command.DisplayName, command.Media).ShouldBe(("pair", "globex", "a", "Name a", "audio"));
        await _peers.Received(1).SendAsync(Arg.Is("acme"), Arg.Any<ICommand<Result<RoomDto>>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task JoiningNeedsGroupCallsOnThisSideAndNoBlock()
    {
        Tenant("acme");
        var chat = External("globex");

        Policy(false, true);
        (await Join().Handle(new JoinRoomCommand(chat.Id, "video", false), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
        Policy(true, false);
        (await Join().Handle(new JoinRoomCommand(chat.Id, "video", false), Ct)).Status.ShouldBe(ResultStatus.Forbidden);

        Policy(true, true);
        _blocks.FirstOrDefaultAsync(Arg.Any<ISpecification<ExternalBlock>>(), Arg.Any<CancellationToken>()).Returns(new ExternalBlock("a", "globex", "z", _clock.Now));
        (await Join().Handle(new JoinRoomCommand(chat.Id, "video", false), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task WithoutAMediaServerOrWhenTheHostRefusesThereIsNoToken()
    {
        Tenant("globex");
        var chat = External("acme");
        _peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<RoomDto>>>(), Arg.Any<CancellationToken>()).Returns(Result<RoomDto>.Forbidden());
        (await Join().Handle(new JoinRoomCommand(chat.Id, "video", false), Ct)).Status.ShouldBe(ResultStatus.Forbidden);

        _options.SfuUrl = null;
        (await Join().Handle(new JoinRoomCommand(chat.Id, "video", false), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
        await _peers.Received(1).SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<RoomDto>>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheHostMintsAGuestTokenWithoutAdminRightsForThatRoomOnly()
    {
        Tenant("acme");
        External("globex");

        var room = (await Request().Handle(Ask(name: "  Zed Guest  "), Ct)).Value;

        room.Room.ShouldBe("chatx-acme-pair");
        var claims = Claims(room.Token);
        claims.GetProperty("sub").GetString().ShouldBe("globex:z");
        claims.GetProperty("name").GetString().ShouldBe("Zed Guest");
        var video = claims.GetProperty("video");
        video.GetProperty("room").GetString().ShouldBe("chatx-acme-pair");
        video.GetProperty("roomJoin").GetBoolean().ShouldBeTrue();
        video.GetProperty("roomAdmin").GetBoolean().ShouldBeFalse();
    }

    [Fact]
    public async Task TheHostRefusesWhatIsNotItsPairItsPolicyOrItsBlockList()
    {
        Tenant("acme");
        External("globex");

        (await Request().Handle(Ask(fromUser: "someone-else"), Ct)).Status.ShouldBe(ResultStatus.NotFound); // not the chat's recorded peer
        (await Request().Handle(Ask(fromTenant: "initech"), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        (await Request().Handle(Ask(media: "hologram"), Ct)).Status.ShouldBe(ResultStatus.Invalid);

        Policy(false, true);
        (await Request().Handle(Ask(), Ct)).Status.ShouldBe(ResultStatus.Forbidden);

        Policy(true, true);
        _blocks.FirstOrDefaultAsync(Arg.Any<ISpecification<ExternalBlock>>(), Arg.Any<CancellationToken>()).Returns(new ExternalBlock("a", "globex", "z", _clock.Now));
        (await Request().Handle(Ask(), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task OnlyTheHostTenantEverMintsATokenForTheOtherSide()
    {
        Tenant("globex"); // globex is the larger id, so acme hosts
        External("acme");
        (await Request().Handle(Ask(fromTenant: "acme"), Ct)).Status.ShouldBe(ResultStatus.Forbidden);

        Tenant("acme");
        _options.SfuApiSecret = null; // no media server: nothing to hand out
        _options.SfuUrl = null;
        External("globex");
        (await Request().Handle(Ask(), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public void TheGroupCallFlagIsSeparateFromTheCallFlagAndNeedsChatsToBeOn()
    {
        var policy = new ExternalPolicy();
        policy.Set(true, ExternalMode.Open, null, allowCalls: true, allowGroupCalls: false);
        ExternalPolicy.AllowsGroupCalls(policy, "globex").ShouldBeFalse();
        ExternalPolicy.AllowsCalls(policy, "globex").ShouldBeTrue();

        policy.Set(true, ExternalMode.Open, null, allowCalls: false, allowGroupCalls: true);
        ExternalPolicy.AllowsGroupCalls(policy, "globex").ShouldBeTrue();
        ExternalPolicy.AllowsCalls(policy, "globex").ShouldBeFalse();

        policy.Set(false, ExternalMode.Open, null, allowCalls: true, allowGroupCalls: true);
        ExternalPolicy.AllowsGroupCalls(policy, "globex").ShouldBeFalse();
        ExternalPolicy.AllowsGroupCalls(null, "globex").ShouldBeFalse();
    }

    // ---- the ring across the door ----

    [Fact]
    public async Task StartingTheCallRingsTheOtherOrganisationsPersonOnlyWhenAsked()
    {
        Tenant("acme");
        var chat = External("globex");
        var sent = new List<object>();
        _peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<Result>>>(), Arg.Any<CancellationToken>())
            .Returns(call => { sent.Add(call.ArgAt<object>(1)); return Result<Result>.Success(Result.Success()); });

        await Join().Handle(new JoinRoomCommand(chat.Id, "video", false), Ct);
        sent.ShouldBeEmpty();

        await Join().Handle(new JoinRoomCommand(chat.Id, "video", true), Ct);
        var ring = sent.ShouldHaveSingleItem().ShouldBeOfType<ReceiveExternalGroupRingCommand>();
        (ring.PairId, ring.FromTenant, ring.FromUser, ring.DisplayName, ring.Media).ShouldBe(("pair", "acme", "a", "Name a", "video"));
    }

    [Fact]
    public async Task ARingThatCannotBeDeliveredDoesNotStopTheCall()
    {
        Tenant("acme");
        var chat = External("globex");
        _peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<Result>>>(), Arg.Any<CancellationToken>()).Returns<Result<Result>>(_ => throw new InvalidOperationException("gone"));

        var room = await Join().Handle(new JoinRoomCommand(chat.Id, "audio", true), Ct);

        room.IsSuccess.ShouldBeTrue();
    }

    private ReceiveExternalGroupRingHandler Ring(ExternalRingThrottle? throttle = null) =>
        new(_chats, _policies, _blocks, new ChatLive(new ServiceCollection().AddSingleton(_notifier).BuildServiceProvider()), Options.Create(_options), _tenant, throttle);

    private static ReceiveExternalGroupRingCommand RingFrom(string tenant = "acme", string user = "z", string media = "video") => new("pair", tenant, user, "Zed Z", media);

    [Fact]
    public async Task TheRingReachesTheLocalPersonWithTheUsualGroupCallNotice()
    {
        Tenant("globex");
        var chat = External("acme");

        (await Ring().Handle(RingFrom(), Ct)).IsSuccess.ShouldBeTrue();

        await _notifier.Received(1).PublishAsync(LiveTopics.User("a"), ChatLive.GroupCallType, Arg.Any<System.Text.Json.JsonElement>(), Arg.Any<long?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheRingIsRefusedForAWrongPeerPolicyBlockOrMedia()
    {
        Tenant("globex");
        External("acme");

        (await Ring().Handle(RingFrom(tenant: "other"), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        (await Ring().Handle(RingFrom(user: "someone"), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        (await Ring().Handle(RingFrom(media: "screen"), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        Policy(groupCalls: false, enabled: true);
        (await Ring().Handle(RingFrom(), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
        Policy(groupCalls: true, enabled: true);
        _blocks.FirstOrDefaultAsync(Arg.Any<ISpecification<ExternalBlock>>(), Arg.Any<CancellationToken>()).Returns(new ExternalBlock("a", "acme", "z", _clock.Now));
        (await Ring().Handle(RingFrom(), Ct)).Status.ShouldBe(ResultStatus.Forbidden);
        await _notifier.DidNotReceiveWithAnyArgs().PublishAsync(default!, default!, default, default, default);
    }

    [Fact]
    public async Task TheSamePairCannotRingAgainWithinTheGap()
    {
        Tenant("globex");
        External("acme");
        var throttle = new ExternalRingThrottle(_clock);
        var handler = Ring(throttle);

        (await handler.Handle(RingFrom(), Ct)).IsSuccess.ShouldBeTrue();
        (await handler.Handle(RingFrom(), Ct)).Status.ShouldBe(ResultStatus.Conflict);
        _clock.Advance(ExternalRingThrottle.Gap + TimeSpan.FromSeconds(1));
        (await handler.Handle(RingFrom(), Ct)).IsSuccess.ShouldBeTrue();
    }

    private IReadRepository<ExternalCallGuest> Colleagues()
    {
        ExternalCallGuest Row(GuestDirection direction, string user, bool? accepted)
        {
            var row = new ExternalCallGuest("pair", direction, user, "Name " + user, _clock.Now);
            if (accepted is { } yes) { if (direction == GuestDirection.Outgoing) row.Answered(yes, _clock.Now); else row.Answer(yes, _clock.Now); }
            return row;
        }
        var repo = Substitute.For<IReadRepository<ExternalCallGuest>>();
        repo.ListAsync(Arg.Any<ISpecification<ExternalCallGuest>>(), Arg.Any<CancellationToken>()).Returns(new List<ExternalCallGuest>
        {
            Row(GuestDirection.Outgoing, "c1", true),    // ours, accepted: rung
            Row(GuestDirection.Outgoing, "c2", null),    // still waiting: not rung
            Row(GuestDirection.Outgoing, "c3", false),   // declined: not rung
            Row(GuestDirection.Incoming, "x1", true),    // theirs: their own side rings them
        });
        return repo;
    }

    [Fact]
    public async Task StartingTheCallRingsOnlyOurAcceptedColleaguesAndOnlyWhenAsked()
    {
        Tenant("acme");
        var chat = External("globex");
        _peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<Result>>>(), Arg.Any<CancellationToken>()).Returns(Result<Result>.Success(Result.Success()));
        var handler = new JoinRoomHandler(_chats, _readCalls, _access, _tenant, new ChatNames(_userNames), new ChatLive(new ServiceCollection().AddSingleton(_notifier).BuildServiceProvider()),
            Options.Create(_options), _clock, _policies, _blocks, _peers, Colleagues());

        await handler.Handle(new JoinRoomCommand(chat.Id, "video", false), Ct);
        await _notifier.DidNotReceiveWithAnyArgs().PublishAsync(default!, default!, default, default, default);

        await handler.Handle(new JoinRoomCommand(chat.Id, "video", true), Ct);
        await _notifier.Received(1).PublishAsync(LiveTopics.User("c1"), ChatLive.GroupCallType, Arg.Is<System.Text.Json.JsonElement>(e => e.GetProperty("pairId").GetString() == "pair" && e.GetProperty("media").GetString() == "video"), Arg.Any<long?>(), Arg.Any<CancellationToken>());
        await _notifier.DidNotReceive().PublishAsync(LiveTopics.User("c2"), Arg.Any<string>(), Arg.Any<System.Text.Json.JsonElement>(), Arg.Any<long?>(), Arg.Any<CancellationToken>());
        await _notifier.DidNotReceive().PublishAsync(LiveTopics.User("c3"), Arg.Any<string>(), Arg.Any<System.Text.Json.JsonElement>(), Arg.Any<long?>(), Arg.Any<CancellationToken>());
        await _notifier.DidNotReceive().PublishAsync(LiveTopics.User("x1"), Arg.Any<string>(), Arg.Any<System.Text.Json.JsonElement>(), Arg.Any<long?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TheRingFromTheOtherOrganisationAlsoReachesOurAcceptedColleagues()
    {
        Tenant("globex");
        External("acme");
        var handler = new ReceiveExternalGroupRingHandler(_chats, _policies, _blocks, new ChatLive(new ServiceCollection().AddSingleton(_notifier).BuildServiceProvider()),
            Options.Create(_options), _tenant, null, Colleagues());

        (await handler.Handle(RingFrom(), Ct)).IsSuccess.ShouldBeTrue();

        await _notifier.Received(1).PublishAsync(LiveTopics.User("a"), ChatLive.GroupCallType, Arg.Any<System.Text.Json.JsonElement>(), Arg.Any<long?>(), Arg.Any<CancellationToken>());
        await _notifier.Received(1).PublishAsync(LiveTopics.User("c1"), ChatLive.GroupCallType, Arg.Any<System.Text.Json.JsonElement>(), Arg.Any<long?>(), Arg.Any<CancellationToken>());
        await _notifier.DidNotReceive().PublishAsync(LiveTopics.User("c2"), Arg.Any<string>(), Arg.Any<System.Text.Json.JsonElement>(), Arg.Any<long?>(), Arg.Any<CancellationToken>());
    }
}
