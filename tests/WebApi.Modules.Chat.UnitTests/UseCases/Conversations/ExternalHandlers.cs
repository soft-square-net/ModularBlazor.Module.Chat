using Ardalis.Specification;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;

namespace soft.square.net.WebApi.Modules.Chat.UnitTests.UseCases.Conversations;

/// <summary>The cross-tenant use cases over substituted repositories and a substituted way across: no database, no second tenant.</summary>
public class ExternalHandlers
{
    private readonly IRepository<ExternalInvitation> _invitations = Substitute.For<IRepository<ExternalInvitation>>();
    private readonly IRepository<ExternalPolicy> _policies = Substitute.For<IRepository<ExternalPolicy>>();
    private readonly IRepository<ChatProfile> _profiles = Substitute.For<IRepository<ChatProfile>>();
    private readonly IRepository<ExternalBlock> _blocks = Substitute.For<IRepository<ExternalBlock>>();
    private readonly IRepository<Conversation> _chats = Substitute.For<IRepository<Conversation>>();
    private readonly IRepository<Message> _messages = Substitute.For<IRepository<Message>>();
    private readonly IExternalPeers _peers = Substitute.For<IExternalPeers>();
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly IUserNames _userNames = Substitute.For<IUserNames>();
    private readonly TestClock _clock = new();
    private readonly ChatNames _names;
    private readonly ChatLive _live = new(new ServiceCollection().BuildServiceProvider());

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ExternalHandlers()
    {
        _names = new ChatNames(_userNames);
        _access.UserId.Returns("a");
        _tenant.TenantId.Returns("acme");
        _peers.OtherTenantIds("acme").Returns(["globex"]);
        _invitations.ListAsync(Arg.Any<ISpecification<ExternalInvitation>>(), Arg.Any<CancellationToken>()).Returns([]);
        PolicyIs(true);
    }

    private void PolicyIs(bool enabled)
    {
        var policy = new ExternalPolicy();
        policy.Set(enabled, ExternalMode.Open, null);
        _policies.FirstOrDefaultAsync(Arg.Any<ISpecification<ExternalPolicy>>(), Arg.Any<CancellationToken>()).Returns(policy);
    }

    private SendInvitationHandler Sender() => new(_invitations, _policies, _peers, _tenant, _access, _names, _clock);

    private void PeerReaches(string? user) =>
        _peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<HandleHolder>>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<HandleHolder>.Success(new HandleHolder(user))));

    [Fact]
    public async Task TheAnswerIsTheSameWhetherOrNotAnyoneWasReached()
    {
        PeerReaches("z");
        var found = await Sender().Handle(new SendInvitationCommand("zed", "hi"), Ct);
        PeerReaches(null);
        var missing = await Sender().Handle(new SendInvitationCommand("nobody", "hi"), Ct);

        found.Value.ShouldBe(missing.Value);
        await _invitations.Received(2).AddAsync(Arg.Any<ExternalInvitation>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AnInvalidHandleNeverReachesAnotherTenant()
    {
        var result = await Sender().Handle(new SendInvitationCommand("x y", "hi"), Ct);
        result.IsSuccess.ShouldBeTrue();
        await _peers.DidNotReceive().SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<HandleHolder>>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InvitationsNeedThePolicyOnAndAreLimitedPerHour()
    {
        PolicyIs(false);
        (await Sender().Handle(new SendInvitationCommand("zed", ""), Ct)).Status.ShouldBe(ResultStatus.Conflict);

        PolicyIs(true);
        var recent = Enumerable.Range(0, SendInvitationHandler.PerHour)
            .Select(i => ExternalInvitation.Outgoing($"p{i}", "a", null, null, "", _clock.Now.AddMinutes(-5))).ToList();
        _invitations.ListAsync(Arg.Any<ISpecification<ExternalInvitation>>(), Arg.Any<CancellationToken>()).Returns(recent);
        (await Sender().Handle(new SendInvitationCommand("zed", ""), Ct)).Status.ShouldBe(ResultStatus.Conflict);
    }

    [Fact]
    public async Task ATenantOffTheAllowListIsNeverAsked()
    {
        var policy = new ExternalPolicy();
        policy.Set(true, ExternalMode.AllowList, ["initech"]);
        _policies.FirstOrDefaultAsync(Arg.Any<ISpecification<ExternalPolicy>>(), Arg.Any<CancellationToken>()).Returns(policy);

        await Sender().Handle(new SendInvitationCommand("zed", ""), Ct);

        await _peers.DidNotReceive().SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<HandleHolder>>>(), Arg.Any<CancellationToken>());
    }

    private ReceiveInvitationHandler Receiver() => new(_profiles, _policies, _blocks, _invitations, _live, _clock);

    private static ChatProfile Profile(string user, string handle, bool discoverable)
    {
        var p = new ChatProfile(user);
        p.Set(handle, discoverable);
        return p;
    }

    [Fact]
    public async Task OnlyADiscoverablePersonWhoHasNotBlockedTheInviterReceivesAnInvitation()
    {
        var command = new ReceiveInvitationCommand("pair", "acme", "a", "Ann", "zed", "hi");
        _profiles.FirstOrDefaultAsync(Arg.Any<ISpecification<ChatProfile>>(), Arg.Any<CancellationToken>()).Returns(Profile("z", "zed", false));
        (await Receiver().Handle(command, Ct)).Value.UserId.ShouldBeNull();

        _profiles.FirstOrDefaultAsync(Arg.Any<ISpecification<ChatProfile>>(), Arg.Any<CancellationToken>()).Returns(Profile("z", "zed", true));
        _blocks.FirstOrDefaultAsync(Arg.Any<ISpecification<ExternalBlock>>(), Arg.Any<CancellationToken>()).Returns(new ExternalBlock("z", "acme", "a", _clock.Now));
        (await Receiver().Handle(command, Ct)).Value.UserId.ShouldBeNull();
        await _invitations.DidNotReceive().AddAsync(Arg.Any<ExternalInvitation>(), Arg.Any<CancellationToken>());

        _blocks.FirstOrDefaultAsync(Arg.Any<ISpecification<ExternalBlock>>(), Arg.Any<CancellationToken>()).Returns((ExternalBlock?)null);
        (await Receiver().Handle(command, Ct)).Value.UserId.ShouldBe("z");
        await _invitations.Received(1).AddAsync(Arg.Is<ExternalInvitation>(i => i.Direction == InvitationDirection.Incoming && i.LocalUserId == "z"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReceivingRefusesATenantTheReceiverDoesNotAllow()
    {
        var policy = new ExternalPolicy();
        policy.Set(true, ExternalMode.DenyList, ["acme"]);
        _policies.FirstOrDefaultAsync(Arg.Any<ISpecification<ExternalPolicy>>(), Arg.Any<CancellationToken>()).Returns(policy);
        _profiles.FirstOrDefaultAsync(Arg.Any<ISpecification<ChatProfile>>(), Arg.Any<CancellationToken>()).Returns(Profile("z", "zed", true));

        (await Receiver().Handle(new ReceiveInvitationCommand("pair", "acme", "a", "Ann", "zed", "hi"), Ct)).Value.UserId.ShouldBeNull();
    }

    private AnswerInvitationHandler Answerer() => new(_invitations, _chats, _policies, _blocks, _peers, _tenant, _access, _names, _live, _clock);

    private ExternalInvitation Incoming()
    {
        _access.UserId.Returns("z");
        _tenant.TenantId.Returns("globex");
        var invitation = ExternalInvitation.Incoming("pair", "z", "acme", "a", "Ann", "hi", _clock.Now);
        _invitations.FirstOrDefaultAsync(Arg.Any<ISpecification<ExternalInvitation>>(), Arg.Any<CancellationToken>()).Returns(invitation);
        return invitation;
    }

    [Fact]
    public async Task AcceptingTellsTheInviterFirstAndNothingChangesIfItCannotBeReached()
    {
        var invitation = Incoming();
        _peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<Result>>(Result.Unavailable()));

        var result = await Answerer().Handle(new AnswerInvitationCommand(1, "accept"), Ct);

        result.Status.ShouldBe(ResultStatus.Conflict);
        invitation.Status.ShouldBe(InvitationStatus.Pending);
        await _chats.DidNotReceive().AddAsync(Arg.Any<Conversation>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AcceptingMakesTheLocalCopyAndDecliningOrBlockingTellsNobody()
    {
        var invitation = Incoming();
        _peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<Result<Result>>(Result.Success()));
        _chats.AddAsync(Arg.Any<Conversation>(), Arg.Any<CancellationToken>()).Returns(ci => ci.Arg<Conversation>());

        var accepted = await Answerer().Handle(new AnswerInvitationCommand(1, "accept"), Ct);
        accepted.Value!.Kind.ShouldBe("external");
        accepted.Value.PeerName.ShouldBe("Ann");
        invitation.Status.ShouldBe(InvitationStatus.Accepted);

        var other = Incoming();
        (await Answerer().Handle(new AnswerInvitationCommand(1, "block"), Ct)).IsSuccess.ShouldBeTrue();
        other.Status.ShouldBe(InvitationStatus.Blocked);
        await _blocks.Received(1).AddAsync(Arg.Is<ExternalBlock>(b => b.UserId == "z" && b.BlockedUserId == "a"), Arg.Any<CancellationToken>());

        var third = Incoming();
        (await Answerer().Handle(new AnswerInvitationCommand(1, "decline"), Ct)).IsSuccess.ShouldBeTrue();
        third.Status.ShouldBe(InvitationStatus.Declined);
    }

    private ReceiveExternalMessageHandler MessageReceiver() => new(_chats, _messages, _policies, _blocks, _live, _clock);

    private Conversation ExternalChat()
    {
        var chat = Conversation.StartExternal("a", "pair", "globex", "z", "Zed", _clock.Now);
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(chat);
        _messages.FirstOrDefaultAsync(Arg.Any<ISpecification<Message>>(), Arg.Any<CancellationToken>()).Returns((Message?)null);
        return chat;
    }

    [Fact]
    public async Task AMessageFromSomeoneElseThanTheRecordedPeerIsRefused()
    {
        ExternalChat();
        var forged = new ReceiveExternalMessageCommand("pair", "globex", "mallory", "m1", "hi", false, _clock.Now);
        (await MessageReceiver().Handle(forged, Ct)).Status.ShouldBe(ResultStatus.NotFound);
        var wrongTenant = new ReceiveExternalMessageCommand("pair", "initech", "z", "m1", "hi", false, _clock.Now);
        (await MessageReceiver().Handle(wrongTenant, Ct)).Status.ShouldBe(ResultStatus.NotFound);
        await _messages.DidNotReceive().AddAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AMessageFromTheRecordedPeerIsStoredAndNeedsThePolicyOn()
    {
        var chat = ExternalChat();
        var command = new ReceiveExternalMessageCommand("pair", "globex", "z", "m1", "salam", false, _clock.Now);

        (await MessageReceiver().Handle(command, Ct)).Value.ShouldBe(1);
        await _messages.Received(1).AddAsync(Arg.Is<Message>(m => m.ExternalId == "m1" && m.SenderId == "z" && !m.PeerPending), Arg.Any<CancellationToken>());
        chat.UnreadFor("a").ShouldBe(1);

        PolicyIs(false);
        (await MessageReceiver().Handle(command with { ExternalId = "m2" }, Ct)).Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task SendingInAnExternalChatIsRefusedWhileThePolicyIsOffAndPushedWhenOn()
    {
        var chat = ExternalChat();
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(chat);
        var sync = new ExternalSync(_peers, _tenant, _messages, _policies);
        var send = new SendMessageHandler(_chats, _messages, _access, _live, _clock, sync);

        PolicyIs(false);
        await Should.ThrowAsync<DomainException>(async () => await send.Handle(new SendMessageCommand(chat.Id, "hello"), Ct));

        PolicyIs(true);
        _peers.SendAsync(Arg.Any<string>(), Arg.Any<ICommand<Result<long>>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(Result<long>.Success(1)));
        var sent = await send.Handle(new SendMessageCommand(chat.Id, "hello"), Ct);
        sent.IsSuccess.ShouldBeTrue();
        await _peers.Received(1).SendAsync("globex", Arg.Is<ICommand<Result<long>>>(c => ((ReceiveExternalMessageCommand)c).Text == "hello"), Arg.Any<CancellationToken>());
        await _messages.Received().UpdateAsync(Arg.Is<Message>(m => !m.PeerPending), Arg.Any<CancellationToken>());
    }
}
