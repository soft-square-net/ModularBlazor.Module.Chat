using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

namespace soft.square.net.WebApi.Modules.Chat.UnitTests.Core.ConversationAggregate;

/// <summary>The conversation's rules, with no database: who may write, how messages are numbered, how unread is counted.</summary>
public class ConversationRules
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    [Fact]
    public void DirectKeyIsTheSameForBothOrders() =>
        Conversation.DirectKey("b", "a").ShouldBe(Conversation.DirectKey("a", "b"));

    [Fact]
    public void ADirectChatNeedsTwoDifferentPeople()
    {
        Should.Throw<DomainException>(() => Conversation.StartDirect("a", "a", Now));
        var chat = Conversation.StartDirect("a", "b", Now);
        chat.Kind.ShouldBe(ConversationKind.Direct);
        chat.Members.Select(m => m.UserId).ShouldBe(["a", "b"]);
    }

    [Fact]
    public void AGroupNeedsATitleAndAnotherMember()
    {
        Should.Throw<DomainException>(() => Conversation.CreateGroup("a", " ", ["b"], Now));
        Should.Throw<DomainException>(() => Conversation.CreateGroup("a", "Desk", ["a"], Now));
        var group = Conversation.CreateGroup("a", " Desk ", ["b", "b", "c"], Now);
        group.Title.ShouldBe("Desk");
        group.Members.Count.ShouldBe(3);
        group.MemberOf("a")!.Role.ShouldBe(MemberRole.Owner);
    }

    [Fact]
    public void MessagesAreNumberedAndTheSenderHasReadThem()
    {
        var chat = Conversation.StartDirect("a", "b", Now);
        var first = chat.Post("a", "hello", Now);
        var second = chat.Post("b", "  مرحبا  ", Now);

        first.Seq.ShouldBe(1);
        second.Seq.ShouldBe(2);
        second.Text.ShouldBe("مرحبا");
        chat.UnreadFor("a").ShouldBe(1); // b's message
        chat.UnreadFor("b").ShouldBe(0); // b wrote last, so b has read everything
    }

    [Fact]
    public void OnlyMembersWriteAndTextIsChecked()
    {
        var chat = Conversation.StartDirect("a", "b", Now);
        Should.Throw<DomainException>(() => chat.Post("c", "hi", Now));
        Should.Throw<DomainException>(() => chat.Post("a", "   ", Now));
        Should.Throw<DomainException>(() => chat.Post("a", new string('x', Conversation.TextMaxLength + 1), Now));
        chat.LastSeq.ShouldBe(0); // a refused message takes no number
    }

    [Fact]
    public void ReadPositionOnlyMovesForwardAndNeverPastTheLastMessage()
    {
        var chat = Conversation.StartDirect("a", "b", Now);
        for (var i = 0; i < 3; i++) chat.Post("a", $"m{i}", Now);

        chat.MarkRead("b", 2);
        chat.MarkRead("b", 1);
        chat.MemberOf("b")!.LastReadSeq.ShouldBe(2);
        chat.MarkRead("b", 99);
        chat.MemberOf("b")!.LastReadSeq.ShouldBe(3);
        chat.UnreadFor("b").ShouldBe(0);
        Should.Throw<DomainException>(() => chat.MarkRead("c", 1));
    }

    [Fact]
    public void ThePreviewKeepsEmojiWholeAndFlattensLines()
    {
        var chat = Conversation.StartDirect("a", "b", Now);
        chat.Post("a", "line one\nline two", Now);
        chat.LastMessagePreview.ShouldBe("line one line two");

        chat.Post("a", string.Concat(Enumerable.Repeat("👩🏽‍💻", 60)), Now);
        chat.LastMessagePreview.ShouldEndWith("…");
        chat.LastMessagePreview.Replace("…", "").Replace("👩🏽‍💻", "").ShouldBe(""); // no half emoji left over
    }
}
