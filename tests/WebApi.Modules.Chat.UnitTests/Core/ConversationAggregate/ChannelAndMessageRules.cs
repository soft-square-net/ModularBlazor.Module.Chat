using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

namespace soft.square.net.WebApi.Modules.Chat.UnitTests.Core.ConversationAggregate;

/// <summary>T2 rules: channels and membership, editing and deleting, mentions, and the Arabic search folding.</summary>
public class ChannelAndMessageRules
{
    private static readonly DateTimeOffset Now = TestClock.Start;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    [Fact]
    public void AnyoneCanJoinAChannelButNotAGroup()
    {
        var channel = Conversation.CreateChannel("a", " News ", Now);
        channel.Title.ShouldBe("News");
        channel.Join("b", Now);
        channel.Join("b", Now); // again is fine
        channel.Members.Count.ShouldBe(2);

        var group = Conversation.CreateGroup("a", "Desk", ["b"], Now);
        Should.Throw<DomainException>(() => group.Join("c", Now));
    }

    [Fact]
    public void OnlyTheOwnerAddsMembersAndDirectChatsStayTwo()
    {
        var group = Conversation.CreateGroup("a", "Desk", ["b"], Now);
        Should.Throw<DomainException>(() => group.AddMembers("b", ["c"], Now));
        group.AddMembers("a", ["c", "c"], Now);
        group.Members.Count.ShouldBe(3);
        Should.Throw<DomainException>(() => Conversation.StartDirect("a", "b", Now).AddMembers("a", ["c"], Now));
    }

    [Fact]
    public void WhenTheOwnerLeavesTheLongestStandingMemberTakesOver()
    {
        var group = Conversation.CreateGroup("a", "Desk", ["b", "c"], Now);
        group.Leave("a").ShouldNotBeNull();
        group.HasMember("a").ShouldBeFalse();
        group.Members.Count(m => m.Role == MemberRole.Owner).ShouldBe(1);
        group.Leave("zzz").ShouldBeNull();
        Should.Throw<DomainException>(() => Conversation.StartDirect("a", "b", Now).Leave("a"));
    }

    [Fact]
    public void MentionsKeepMembersOnlyAndNeverTheSender()
    {
        var group = Conversation.CreateGroup("a", "Desk", ["b", "c"], Now);
        var message = group.Post("a", "hi @b @x @a", Now, ["b", "x", "a", "b"]);
        message.Mentions.ShouldBe(["b"]);
    }

    [Fact]
    public void OnlyTheSenderEditsAndOnlyWithinTheWindow()
    {
        var chat = Conversation.StartDirect("a", "b", Now);
        var message = chat.Post("a", "first", Now);

        Should.Throw<DomainException>(() => message.Edit("b", "x", [], Now, Window));
        Should.Throw<DomainException>(() => message.Edit("a", "  ", [], Now, Window));
        Should.Throw<DomainException>(() => message.Edit("a", "late", [], Now.AddMinutes(16), Window));

        message.Edit("a", " مرحبا ", [], Now.AddMinutes(5), Window);
        message.Text.ShouldBe("مرحبا");
        message.EditedAt.ShouldBe(Now.AddMinutes(5));
    }

    [Fact]
    public void DeletingLeavesATombstoneThatSearchCannotFind()
    {
        var group = Conversation.CreateGroup("a", "Desk", ["b"], Now);
        var message = group.Post("b", "secret plan", Now);

        Should.Throw<DomainException>(() => message.Delete("c", byOwner: false, Now));
        message.Delete("a", byOwner: true, Now); // the owner may
        message.IsDeleted.ShouldBeTrue();
        message.Text.ShouldBe("");
        message.SearchText.ShouldBe("");
        message.Seq.ShouldBe(1); // the number stays
        Should.Throw<DomainException>(() => message.Edit("b", "again", [], Now, Window));
    }

    [Fact]
    public void ThePreviewFollowsTheNewestMessage()
    {
        var chat = Conversation.StartDirect("a", "b", Now);
        var first = chat.Post("a", "one", Now);
        var second = chat.Post("a", "two", Now);

        first.Delete("a", false, Now);
        chat.MessageChanged(first);
        chat.LastMessagePreview.ShouldBe("two"); // not the newest: unchanged

        second.Delete("a", false, Now);
        chat.MessageChanged(second);
        chat.LastMessagePreview.ShouldBe("");
    }

    [Theory]
    [InlineData("أحمد", "احمد")]
    [InlineData("مَدرَسة", "مدرسه")]
    [InlineData("مدرسـة", "مدرسه")]
    [InlineData("على", "علي")]
    [InlineData("رقم ١٢٣ و ۴۵۶", "رقم 123 و 456")]
    [InlineData("Hello WORLD", "hello world")]
    public void SearchFoldingIgnoresHowArabicIsTyped(string typed, string folded) =>
        ArabicText.Normalize(typed).ShouldBe(folded);

    [Fact]
    public void AMessageCanBeOnlyFiles()
    {
        var chat = Conversation.StartDirect("a", "b", Now);
        var message = chat.Post("a", "  ", Now, null, [new MessageAttachment("7", "plan.pdf", 10, "application/pdf")]);
        message.Text.ShouldBe("");
        message.Attachments.Single().FileId.ShouldBe("7");
        chat.LastMessagePreview.ShouldContain("plan.pdf");
    }

    [Fact]
    public void FilesAreLimitedAndNeedAnIdAndAName()
    {
        var chat = Conversation.StartDirect("a", "b", Now);
        var six = Enumerable.Range(1, 6).Select(i => new MessageAttachment(i.ToString(), "f", 1, ""));
        Should.Throw<DomainException>(() => chat.Post("a", "x", Now, null, six));
        Should.Throw<DomainException>(() => chat.Post("a", "x", Now, null, [new MessageAttachment("", "f", 1, "")]));
        Should.Throw<DomainException>(() => chat.Post("a", "", Now, null, null));
    }

    [Fact]
    public void DeletingRemovesTheFileLinks()
    {
        var chat = Conversation.StartDirect("a", "b", Now);
        var message = chat.Post("a", "see", Now, null, [new MessageAttachment("7", "plan.pdf", 10, "")]);
        message.Delete("a", false, Now);
        message.Attachments.ShouldBeEmpty();
    }
}
