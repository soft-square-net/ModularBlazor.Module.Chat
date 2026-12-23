using Ardalis.Specification;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ModerationAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.Moderation;

namespace soft.square.net.WebApi.Modules.Chat.UnitTests.UseCases.Conversations;

/// <summary>A legal hold stops people from editing or deleting the held messages themselves.</summary>
public class HoldHandlers
{
    private readonly IRepository<Conversation> _chats = Substitute.For<IRepository<Conversation>>();
    private readonly IRepository<Message> _messages = Substitute.For<IRepository<Message>>();
    private readonly IReadRepository<LegalHold> _holds = Substitute.For<IReadRepository<LegalHold>>();
    private readonly IAccessScopes _access = Substitute.For<IAccessScopes>();
    private readonly TestClock _clock = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private (Conversation Chat, Message Message) Seed(bool held)
    {
        var chat = Conversation.CreateChannel("a", "News", _clock.Now);
        var message = chat.Post("a", "hello", _clock.Now);
        _access.UserId.Returns("a");
        _chats.FirstOrDefaultAsync(Arg.Any<ISpecification<Conversation>>(), Arg.Any<CancellationToken>()).Returns(chat);
        _messages.FirstOrDefaultAsync(Arg.Any<ISpecification<Message>>(), Arg.Any<CancellationToken>()).Returns(message);
        _holds.ListAsync(Arg.Any<ISpecification<LegalHold>>(), Arg.Any<CancellationToken>())
            .Returns(held ? [new LegalHold("conversation", chat.Id.ToString(), "case", "mod", _clock.Now)] : []);
        return (chat, message);
    }

    private ChatLive Live => new(new ServiceCollection().BuildServiceProvider());

    [Fact]
    public async Task AHeldMessageCannotBeDeletedOrEditedByItsAuthor()
    {
        var (chat, _) = Seed(held: true);
        var delete = new DeleteMessageHandler(_chats, _messages, _access, Live, _clock, null, new HoldGuard(_holds));
        var edit = new EditMessageHandler(_chats, _messages, _access, Options.Create(new ChatOptions()), Live, _clock, null, new HoldGuard(_holds));

        (await delete.Handle(new DeleteMessageCommand(chat.Id, 1), Ct)).Status.ShouldBe(ResultStatus.Conflict);
        (await edit.Handle(new EditMessageCommand(chat.Id, 1, "changed", []), Ct)).Status.ShouldBe(ResultStatus.Conflict);
        await _messages.DidNotReceive().UpdateAsync(Arg.Any<Message>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WithoutAHoldTheAuthorCanStillDelete()
    {
        var (chat, message) = Seed(held: false);
        var delete = new DeleteMessageHandler(_chats, _messages, _access, Live, _clock, null, new HoldGuard(_holds));

        (await delete.Handle(new DeleteMessageCommand(chat.Id, 1), Ct)).IsSuccess.ShouldBeTrue();
        message.IsDeleted.ShouldBeTrue();
    }
}
