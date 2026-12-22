using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;

namespace soft.square.net.WebApi.Modules.Chat.UnitTests.Core.ConversationAggregate;

/// <summary>T3 rules: chats with another tenant, the policy, handles and invitations.</summary>
public class ExternalRules
{
    private static readonly DateTimeOffset Now = TestClock.Start;

    private static Conversation External() => Conversation.StartExternal("a", "pair1", "globex", "z", "Zed", Now);

    [Fact]
    public void AnExternalChatHasOnlyTheLocalMemberAndAKeyBothCopiesShare()
    {
        var chat = External();
        chat.Kind.ShouldBe(ConversationKind.External);
        chat.Members.Select(m => m.UserId).ShouldBe(["a"]);
        chat.Key.ShouldBe(Conversation.ExternalKey("pair1"));
        chat.PeerTenantId.ShouldBe("globex");
        chat.PeerName.ShouldBe("Zed");
        Should.Throw<DomainException>(() => chat.Leave("a"));
        Should.Throw<DomainException>(() => chat.AddMembers("a", ["b"], Now));
    }

    [Fact]
    public void ExternalChatsCarryTextOnlyAndMarkTheMessagePendingForTheOtherTenant()
    {
        var chat = External();
        Should.Throw<DomainException>(() => chat.Post("a", "see", Now, null, [new MessageAttachment("1", "f.pdf", 1, "")]));
        var message = chat.Post("a", "hello", Now);
        message.ExternalId.ShouldNotBeEmpty();
        message.PeerPending.ShouldBeTrue();
        message.MarkDelivered();
        message.PeerPending.ShouldBeFalse();
        message.Edit("a", "hello there", [], Now, TimeSpan.FromMinutes(15));
        message.PeerPending.ShouldBeTrue(); // the edit still has to go over
    }

    [Fact]
    public void ReceivingTakesTheNextNumberAndARepeatChangesNothing()
    {
        var chat = External();
        var first = chat.ReceiveExternal(null, "m1", "salam", false, Now, Now);
        first.Seq.ShouldBe(1);
        first.SenderId.ShouldBe("z");
        first.PeerPending.ShouldBeFalse();

        var again = chat.ReceiveExternal(first, "m1", "salam", false, Now, Now);
        again.ShouldBeSameAs(first);
        chat.LastSeq.ShouldBe(1);

        chat.ReceiveExternal(first, "m1", "salam alaikum", false, Now, Now.AddMinutes(1));
        first.Text.ShouldBe("salam alaikum");
        first.EditedAt.ShouldNotBeNull();
        chat.LastMessagePreview.ShouldBe("salam alaikum");

        chat.ReceiveExternal(first, "m1", "", true, Now, Now.AddMinutes(2));
        first.IsDeleted.ShouldBeTrue();
        chat.LastMessagePreview.ShouldBe("");
        chat.UnreadFor("a").ShouldBe(1);
    }

    [Fact]
    public void OnlyAnExternalChatTakesMessagesFromAnotherTenant()
    {
        var direct = Conversation.StartDirect("a", "b", Now);
        Should.Throw<DomainException>(() => direct.ReceiveExternal(null, "m", "hi", false, Now, Now));
    }

    [Theory]
    [InlineData("Ann_1", true)]
    [InlineData("@Ann.Lee", true)]
    [InlineData("ab", false)]
    [InlineData("-ann", false)]
    [InlineData("ann smith", false)]
    [InlineData("اسم", false)]
    public void HandlesAreLowerCaseAsciiWords(string handle, bool valid) =>
        ChatProfile.IsValidHandle(ChatProfile.NormalizeHandle(handle)).ShouldBe(valid);

    [Fact]
    public void BeingFoundNeedsAHandle()
    {
        var profile = new ChatProfile("a");
        Should.Throw<DomainException>(() => profile.Set("", true));
        Should.Throw<DomainException>(() => profile.Set("x y", false));
        profile.Set("@Ann.Lee", true);
        profile.Handle.ShouldBe("ann.lee");
        profile.Discoverable.ShouldBeTrue();
    }

    [Fact]
    public void ThePolicyIsOffUntilSwitchedOnAndFollowsItsList()
    {
        var policy = new ExternalPolicy();
        policy.Allows("globex").ShouldBeFalse();
        ExternalPolicy.Allows(null, "globex").ShouldBeFalse();

        policy.Set(true, ExternalMode.Open, null);
        policy.Allows("globex").ShouldBeTrue();

        policy.Set(true, ExternalMode.AllowList, ["Globex", "initech"]);
        policy.Allows("GLOBEX").ShouldBeTrue();
        policy.Allows("umbrella").ShouldBeFalse();

        policy.Set(true, ExternalMode.DenyList, ["globex"]);
        policy.Allows("globex").ShouldBeFalse();
        policy.Allows("umbrella").ShouldBeTrue();

        policy.Set(false, ExternalMode.Open, null);
        policy.Allows("umbrella").ShouldBeFalse();
    }

    [Fact]
    public void AnInvitationHasNoLinksIsShortAndLapsesAfterFourteenDays()
    {
        Should.Throw<DomainException>(() => ExternalInvitation.CleanNote("see https://x.example"));
        Should.Throw<DomainException>(() => ExternalInvitation.CleanNote("go to www.x.example"));
        Should.Throw<DomainException>(() => ExternalInvitation.CleanNote(new string('x', 201)));

        var invitation = ExternalInvitation.Incoming("p", "a", "globex", "z", "Zed", "hello", Now);
        invitation.IsOpen(Now.AddDays(13)).ShouldBeTrue();
        invitation.IsOpen(Now.AddDays(15)).ShouldBeFalse();
        Should.Throw<DomainException>(() => invitation.Accept(Now.AddDays(15)));

        invitation.Accept(Now.AddDays(1));
        invitation.Status.ShouldBe(InvitationStatus.Accepted);
        Should.Throw<DomainException>(() => invitation.Decline(Now.AddDays(1))); // answered once
    }

    [Fact]
    public void OnlyTheInvitedCanAnswerAndTheInviterSideStaysPending()
    {
        var outgoing = ExternalInvitation.Outgoing("p", "a", "globex", "z", "hi", Now);
        Should.Throw<DomainException>(() => outgoing.Accept(Now));
        outgoing.Status.ShouldBe(InvitationStatus.Pending);

        outgoing.Accepted("globex", "z", "Zed", Now);
        outgoing.Status.ShouldBe(InvitationStatus.Accepted);
        outgoing.OtherName.ShouldBe("Zed");
    }
}
