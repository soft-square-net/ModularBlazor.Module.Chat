using Ardalis.Specification;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Activity;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

namespace soft.square.net.WebApi.Modules.Chat.UnitTests.UseCases.Conversations;

/// <summary>T4: presence, notices, the badge and the system message, over substituted repositories.</summary>
public class ActivityHandlers
{
    private readonly IRepository<Conversation> _chats = Substitute.For<IRepository<Conversation>>();
    private readonly IReadRepository<Conversation> _readChats = Substitute.For<IReadRepository<Conversation>>();
    private readonly IReadRepository<ExternalInvitation> _readInvitations = Substitute.For<IReadRepository<ExternalInvitation>>();
    private readonly IRepository<Message> _messages = Substitute.For<IRepository<Message>>();
    private readonly IRepository<ChatNotice> _notices = Substitute.For<IRepository<ChatNotice>>();
    private readonly IRepository<ExternalInvitation> _invitations = Substitute.For<IRepository<ExternalInvitation>>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly ITenantContext _tenant = Substitute.For<ITenantContext>();
    private readonly TestClock _clock = new();
    private readonly ChatLive _live = new(new ServiceCollection().BuildServiceProvider());
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ActivityHandlers()
    {
        _access.UserId.Returns("a");
        _tenant.TenantId.Returns("acme");
        _readInvitations.ListAsync(Arg.Any<ISpecification<ExternalInvitation>>(), Arg.Any<CancellationToken>()).Returns([]);
    }

    [Fact]
    public void ThePresenceWindowIsTheOnlyThingThatKeepsSomeoneOnline()
    {
        var presence = new PresenceTracker();
        var window = TimeSpan.FromSeconds(75);
        presence.Touch("acme", "a", _clock.Now);
        presence.Online("acme", ["a", "b"], _clock.Now.AddSeconds(60), window).ShouldBe(["a"]);
        presence.Online("acme", ["a"], _clock.Now.AddSeconds(76), window).ShouldBeEmpty();
        presence.Online("globex", ["a"], _clock.Now, window).ShouldBeEmpty(); // another tenant's "a" is not this one
        presence.Sweep(_clock.Now.AddMinutes(10), window);
        presence.Online("acme", ["a"], _clock.Now, window).ShouldBeEmpty();
    }

    [Fact]
    public async Task PresenceIsOnlyReportedForPeopleTheCallerSharesAChatWith()
    {
        var presence = new PresenceTracker();
        presence.Touch("acme", "b", _clock.Now);
        presence.Touch("acme", "stranger", _clock.Now);
        _readChats.ListAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns([Conversation.StartDirect("a", "b", _clock.Now)]);
        var handler = new GetPresenceHandler(_readChats, presence, _access, _tenant, _clock, Options.Create(new ChatOptions()));

        (await handler.Handle(new GetPresenceQuery(), Ct)).Value.ShouldBe(["b"]);
    }

    [Fact]
    public void TheSystemWritesOnlyIntoChannelsAndGroupsWithoutMovingAnyonesReadPosition()
    {
        var channel = Conversation.CreateChannel("a", "News", _clock.Now);
        var message = channel.PostSystem("  Post 7 was published  ", _clock.Now);
        message.SenderId.ShouldBe(Conversation.SystemSenderId);
        message.Text.ShouldBe("Post 7 was published");
        channel.UnreadFor("a").ShouldBe(1);

        Should.Throw<DomainException>(() => Conversation.StartDirect("a", "b", _clock.Now).PostSystem("x", _clock.Now));
        Should.Throw<DomainException>(() => channel.PostSystem("  ", _clock.Now));
    }

    [Fact]
    public async Task TheSystemMessageFindsTheChannelByIdOrExactTitle()
    {
        var channel = Conversation.CreateChannel("a", "News", _clock.Now);
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(channel);
        _chats.ListAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns([channel]);
        var handler = new PostSystemMessageHandler(_chats, _messages, _live, _clock);

        (await handler.Handle(new PostSystemMessageCommand("news", "Hello"), Ct)).Value.SenderId.ShouldBe("system");
        await _messages.Received(1).AddAsync(Arg.Is<Message>(m => m.Text == "Hello"), Arg.Any<CancellationToken>());

        _chats.ListAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns([]);
        (await handler.Handle(new PostSystemMessageCommand("Nothing", "Hello"), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        (await handler.Handle(new PostSystemMessageCommand(" ", "Hello"), Ct)).Status.ShouldBe(ResultStatus.Invalid);
    }

    private MakeNoticesHandler Notifier(bool mail = false, IIntegrationEvents? events = null)
    {
        var services = new ServiceCollection();
        if (events is not null) services.AddSingleton(events);
        return new MakeNoticesHandler(_readChats, _notices, Options.Create(new ChatOptions { NoticeAfterMinutes = 10, MailDigest = mail }), _tenant, services.BuildServiceProvider(), _clock);
    }

    private Conversation UnreadChannel()
    {
        var channel = Conversation.CreateChannel("a", "News", _clock.Now);
        channel.Join("b", _clock.Now);
        channel.Post("a", "salam", _clock.Now);
        return channel;
    }

    [Fact]
    public async Task ANoticeWaitsUntilTheMessageHasBeenUnreadForTheSetTimeAndIsMadeOnlyForThoseWhoHaveNotRead()
    {
        var channel = UnreadChannel();
        _readChats.ListAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns([channel]);
        _notices.ListAsync(Arg.Any<ISpecification<ChatNotice>>(), Arg.Any<CancellationToken>()).Returns([]);

        (await Notifier().Handle(new MakeNoticesCommand(), Ct)).Value.ShouldBe(0); // only 0 minutes old

        _clock.Advance(TimeSpan.FromMinutes(11));
        (await Notifier().Handle(new MakeNoticesCommand(), Ct)).Value.ShouldBe(1);
        await _notices.Received(1).AddAsync(Arg.Is<ChatNotice>(n => n.UserId == "b" && n.Unread == 1), Arg.Any<CancellationToken>()); // the sender has read their own
    }

    [Fact]
    public async Task ANoticeIsNotMadeAgainForTheSameMessagesButIsForNewOnes()
    {
        var channel = UnreadChannel();
        _clock.Advance(TimeSpan.FromMinutes(11));
        var notice = new ChatNotice("b", channel.Id, channel.LastSeq, 1, _clock.Now);
        _readChats.ListAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns([channel]);
        _notices.ListAsync(Arg.Any<ISpecification<ChatNotice>>(), Arg.Any<CancellationToken>()).Returns([notice]);

        (await Notifier().Handle(new MakeNoticesCommand(), Ct)).Value.ShouldBe(0);

        channel.Post("a", "more", _clock.Now.AddMinutes(-11)); // newer message, itself already 11 minutes old
        (await Notifier().Handle(new MakeNoticesCommand(), Ct)).Value.ShouldBe(1);
        notice.Unread.ShouldBe(2);
    }

    [Fact]
    public async Task TheMailDigestIsOffByDefaultAndWhenOnSendsOneMailPerPersonAndMarksTheNotice()
    {
        var channel = UnreadChannel();
        _clock.Advance(TimeSpan.FromMinutes(11));
        _readChats.ListAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns([channel]);
        var made = new List<ChatNotice>();
        _notices.ListAsync(Arg.Any<ISpecification<ChatNotice>>(), Arg.Any<CancellationToken>()).Returns(_ => made);
        _notices.AddAsync(Arg.Any<ChatNotice>(), Arg.Any<CancellationToken>()).Returns(ci => { made.Add(ci.Arg<ChatNotice>()); return ci.Arg<ChatNotice>(); });
        var events = Substitute.For<IIntegrationEvents>();

        await Notifier(mail: false, events).Handle(new MakeNoticesCommand(), Ct);
        events.ReceivedCalls().ShouldBeEmpty();

        made.Clear();
        await Notifier(mail: true, events).Handle(new MakeNoticesCommand(), Ct);
        events.ReceivedCalls().Count().ShouldBe(1);
        made.Single().MailedAt.ShouldNotBeNull();
    }

    [Fact]
    public async Task TheBadgeCountsUnreadChatsAndOpenIncomingInvitations()
    {
        var channel = UnreadChannel();
        _readChats.ListAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns([channel]);
        _access.UserId.Returns("b");
        _readInvitations.ListAsync(Arg.Any<ISpecification<ExternalInvitation>>(), Arg.Any<CancellationToken>()).Returns(
        [
            ExternalInvitation.Incoming("p1", "b", "globex", "z", "Zed", "hi", _clock.Now),
            ExternalInvitation.Outgoing("p2", "b", "globex", "z", "hi", _clock.Now)
        ]);

        var badge = (await new GetBadgeHandler(_readChats, _readInvitations, _access, _clock).Handle(new GetBadgeQuery(), Ct)).Value;

        badge.ShouldBe(new BadgeDto(2, 1, 1));
    }

    [Fact]
    public async Task ReadingEverythingClearsTheNoticeAndTellsTheOtherMemberOfADirectChat()
    {
        var chat = Conversation.StartDirect("a", "b", _clock.Now);
        chat.Post("a", "hi", _clock.Now);
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(chat);
        var notice = new ChatNotice("b", chat.Id, 1, 1, _clock.Now);
        _notices.FirstOrDefaultAsync(Arg.Any<ISpecification<ChatNotice>>(), Arg.Any<CancellationToken>()).Returns(notice);
        _access.UserId.Returns("b");

        await new MarkReadHandler(_chats, _access, _live, _notices).Handle(new MarkReadCommand(chat.Id, 1), Ct);

        await _notices.Received(1).DeleteAsync(notice, Arg.Any<CancellationToken>());
        ConversationDto.From(chat, "a", new Dictionary<string, string>()).PeerLastReadSeq.ShouldBe(1);
    }
}
