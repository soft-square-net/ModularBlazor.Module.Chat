namespace soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

/// <summary>
/// "You have unread messages in this chat", one row per user and conversation, kept up to date as more arrive. It is made by the
/// notice job after the messages have been unread for a while, shown in the chat page, and cleared when the user reads the chat.
/// <see cref="MailedAt"/> is set once a mail went out for it, so a notice is never mailed twice for the same messages.
/// </summary>
public sealed class ChatNotice : AggregateRoot<int>, ITenantOwned
{
    private ChatNotice() { } // EF Core

    public ChatNotice(string userId, int conversationId, long seq, int unread, DateTimeOffset now)
    {
        UserId = userId;
        ConversationId = conversationId;
        Seq = seq;
        Unread = unread;
        CreatedAt = now;
    }

    public string TenantId { get; set; } = "";
    public string UserId { get; private set; } = "";
    public int ConversationId { get; private set; }

    /// <summary>The newest message number the notice was made for.</summary>
    public long Seq { get; private set; }

    public long Unread { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? MailedAt { get; private set; }

    /// <summary>More arrived since: the notice now covers up to <paramref name="seq"/> and may be mailed again.</summary>
    public void Update(long seq, long unread)
    {
        if (seq <= Seq) return;
        Seq = seq;
        Unread = unread;
        MailedAt = null;
    }

    public void MarkMailed(DateTimeOffset now) => MailedAt = now;
}
