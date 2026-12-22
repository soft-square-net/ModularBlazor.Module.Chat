using Ardalis.Specification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

namespace soft.square.net.WebApi.Modules.Chat.UnitTests.UseCases.Conversations;

/// <summary>The chat use cases over substituted repositories and platform contracts: no database, no host.</summary>
public class ConversationHandlers
{
    private readonly IRepository<Conversation> _chats = Substitute.For<IRepository<Conversation>>();
    private readonly IReadRepository<Conversation> _reader = Substitute.For<IReadRepository<Conversation>>();
    private readonly IRepository<Message> _messages = Substitute.For<IRepository<Message>>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly IUserSearch _users = Substitute.For<IUserSearch>();
    private readonly IUserNames _userNames = Substitute.For<IUserNames>();
    private readonly TestClock _clock = new();
    private readonly ChatNames _names;
    private readonly ChatLive _live = new(new ServiceCollection().BuildServiceProvider()); // no live hub: sends nothing

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ConversationHandlers() => _names = new ChatNames(_userNames);

    private static UserSearchPage Page(params (string Id, string Status)[] people) =>
        new([.. people.Select(p => new UserSummary(p.Id, p.Id, null, p.Status))], false, false);

    private Conversation Stored(string me = "a")
    {
        _access.UserId.Returns(me);
        var chat = Conversation.StartDirect("a", "b", _clock.Now);
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(chat);
        _reader.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(chat);
        return chat;
    }

    [Fact]
    public async Task StartDirectNeedsASignedInCaller()
    {
        var result = await new StartDirectHandler(_chats, _access, _users, _names, _live, _clock).Handle(new StartDirectCommand("b"), Ct);
        result.Status.ShouldBe(ResultStatus.Unauthorized);
    }

    [Fact]
    public async Task StartDirectRefusesYourselfAndPeopleOutsideTheTenant()
    {
        _access.UserId.Returns("a");
        var handler = new StartDirectHandler(_chats, _access, _users, _names, _live, _clock);

        (await handler.Handle(new StartDirectCommand("a"), Ct)).Status.ShouldBe(ResultStatus.Invalid);

        _users.SearchAsync(Arg.Any<UserSearchRequest>(), Arg.Any<CancellationToken>()).Returns(Page(("b", UserStatuses.Suspended)));
        (await handler.Handle(new StartDirectCommand("b"), Ct)).Status.ShouldBe(ResultStatus.NotFound);
        await _chats.DidNotReceiveWithAnyArgs().AddAsync(default!, Ct);
    }

    [Fact]
    public async Task StartDirectCreatesTheChatOnceThenReturnsIt()
    {
        _access.UserId.Returns("a");
        _users.SearchAsync(Arg.Any<UserSearchRequest>(), Arg.Any<CancellationToken>()).Returns(Page(("b", UserStatuses.Active)));
        _chats.AddAsync(Arg.Any<Conversation>(), Arg.Any<CancellationToken>()).Returns(call => call.Arg<Conversation>());
        var handler = new StartDirectHandler(_chats, _access, _users, _names, _live, _clock);

        var first = await handler.Handle(new StartDirectCommand("b"), Ct);
        first.IsSuccess.ShouldBeTrue();
        first.Value.Created.ShouldBeTrue();

        var existing = Conversation.StartDirect("a", "b", _clock.Now);
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(existing);
        var again = await handler.Handle(new StartDirectCommand("b"), Ct);
        again.Value.Created.ShouldBeFalse();
    }

    [Fact]
    public async Task SendingByANonMemberLooksLikeAMissingConversation()
    {
        Stored(me: "intruder");
        var result = await new SendMessageHandler(_chats, _messages, _access, _live, _clock).Handle(new SendMessageCommand(1, "hi"), Ct);

        result.Status.ShouldBe(ResultStatus.NotFound);
        await _messages.DidNotReceiveWithAnyArgs().AddAsync(default!, Ct);
    }

    [Fact]
    public async Task SendingSavesTheNumberedMessage()
    {
        var chat = Stored();
        var result = await new SendMessageHandler(_chats, _messages, _access, _live, _clock).Handle(new SendMessageCommand(1, "مرحبا hello"), Ct);

        result.IsSuccess.ShouldBeTrue();
        result.Value.Seq.ShouldBe(1);
        result.Value.Text.ShouldBe("مرحبا hello");
        chat.LastSeq.ShouldBe(1);
        await _messages.Received(1).AddAsync(Arg.Is<Message>(m => m.SenderId == "a"), Ct);
    }

    [Fact]
    public async Task MarkingReadStoresThePosition()
    {
        var chat = Stored(me: "b");
        chat.Post("a", "one", _clock.Now);

        var result = await new MarkReadHandler(_chats, _access, _live).Handle(new MarkReadCommand(1, 1), Ct);

        result.Value.ShouldBe(1);
        chat.UnreadFor("b").ShouldBe(0);
        await _chats.Received(1).UpdateAsync(chat, Ct);
    }

    [Fact]
    public async Task NamesFallBackToTheIdWhenIdentityIsDown()
    {
        _userNames.ResolveAsync(Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns<Task<IReadOnlyList<UserDisplayName>>>(_ => throw new UserNamesUnavailableException("down"));
        (await _names.ResolveAsync(["a", "b"], Ct)).ShouldBe(new Dictionary<string, string> { ["a"] = "a", ["b"] = "b" });
    }

    [Fact]
    public async Task FindingPeopleNeedsTwoCharactersAndHidesTheCaller()
    {
        _access.UserId.Returns("a");
        _users.SearchAsync(Arg.Any<UserSearchRequest>(), Arg.Any<CancellationToken>())
            .Returns(Page(("a", UserStatuses.Active), ("b", UserStatuses.Active), ("c", UserStatuses.Suspended)));
        var handler = new FindPeopleHandler(_users, _access);

        (await handler.Handle(new FindPeopleQuery("x"), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        (await handler.Handle(new FindPeopleQuery("ab"), Ct)).Value.Select(p => p.UserId).ShouldBe(["b"]);
    }

    [Fact]
    public async Task MessagesNeedAMemberAndAValidPage()
    {
        Stored(me: "intruder");
        var handler = new GetMessagesHandler(_reader, Substitute.For<IReadRepository<Message>>(), _access, Options.Create(new ChatOptions { MaxPageSize = 50 }));

        (await handler.Handle(new GetMessagesQuery(1, null, null, 0), Ct)).Status.ShouldBe(ResultStatus.Invalid);
        (await handler.Handle(new GetMessagesQuery(1, null, null, 10), Ct)).Status.ShouldBe(ResultStatus.NotFound);
    }

    [Fact]
    public async Task JoiningAGroupLooksLikeAMissingChannel()
    {
        Stored(me: "c"); // a direct chat
        var result = await new JoinChannelHandler(_chats, _access, _names, _live, _clock).Handle(new JoinChannelCommand(1), Ct);
        result.Status.ShouldBe(ResultStatus.NotFound);
    }

    [Fact]
    public async Task DeletingSomeoneElsesMessageInADirectChatIsRefused()
    {
        var chat = Stored(me: "b");
        var message = chat.Post("a", "mine", _clock.Now);
        _messages.FirstOrDefaultAsync(Arg.Any<ISpecification<Message>>(), Arg.Any<CancellationToken>()).Returns(message);

        var handler = new DeleteMessageHandler(_chats, _messages, _access, _live, _clock);
        await Should.ThrowAsync<DomainException>(async () => await handler.Handle(new DeleteMessageCommand(1, 1), Ct)); // 409 at the endpoint
    }

    [Fact]
    public async Task EditingKeepsOnlyMembersAsMentions()
    {
        var chat = Stored(me: "a");
        var message = chat.Post("a", "hello", _clock.Now);
        _messages.FirstOrDefaultAsync(Arg.Any<ISpecification<Message>>(), Arg.Any<CancellationToken>()).Returns(message);

        var handler = new EditMessageHandler(_chats, _messages, _access, Options.Create(new ChatOptions()), _live, _clock);
        var result = await handler.Handle(new EditMessageCommand(1, 1, "hello @b @zzz", ["b", "zzz"]), Ct);

        result.Value.MentionIds.ShouldBe(["b"]);
        result.Value.EditedAt.ShouldNotBeNull();
        chat.LastMessagePreview.ShouldBe("hello @b @zzz");
    }

    [Fact]
    public async Task SearchNeedsTwoCharactersAfterFolding()
    {
        _access.UserId.Returns("a");
        var handler = new SearchMessagesHandler(_reader, Substitute.For<IReadRepository<Message>>(), _access, Options.Create(new ChatOptions()));
        (await handler.Handle(new SearchMessagesQuery("ـ ـ"), Ct)).Status.ShouldBe(ResultStatus.Invalid); // only tatweel
    }

    [Fact]
    public async Task RetentionDoesNothingWhileTheSettingIsZero()
    {
        var result = await new PurgeOldMessagesHandler(_messages, Options.Create(new ChatOptions()), _clock).Handle(new PurgeOldMessagesCommand(), Ct);
        result.Value.ShouldBe(0);
        await _messages.DidNotReceive().ListAsync(Arg.Any<ISpecification<Message>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RetentionTombstonesWhatTheSpecificationReturns()
    {
        var chat = Stored();
        var old = chat.Post("a", "old", _clock.Now.AddDays(-90), null, [new MessageAttachment("f1", "x.pdf", 1, "")]);
        _messages.ListAsync(Arg.Any<ISpecification<Message>>(), Arg.Any<CancellationToken>()).Returns([old]);

        var result = await new PurgeOldMessagesHandler(_messages, Options.Create(new ChatOptions { RetentionDays = 30 }), _clock).Handle(new PurgeOldMessagesCommand(), Ct);

        result.Value.ShouldBe(1);
        old.IsDeleted.ShouldBeTrue();
        old.Text.ShouldBe("");
        old.Attachments.ShouldBeEmpty();
    }
}
