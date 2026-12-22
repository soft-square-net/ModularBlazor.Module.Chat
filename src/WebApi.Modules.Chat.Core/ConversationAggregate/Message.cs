namespace soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

/// <summary>A message: numbered inside its conversation (<see cref="Seq"/>), written by one member. Made by <see cref="Conversation.Post"/>.</summary>
public sealed class Message : AggregateRoot<long>, ITenantOwned
{
    private Message() { } // EF Core

    internal Message(int conversationId, long seq, string senderId, string text, DateTimeOffset createdAt)
    {
        ConversationId = conversationId;
        Seq = seq;
        SenderId = senderId;
        Text = text;
        CreatedAt = createdAt;
    }

    public string TenantId { get; set; } = "";
    public int ConversationId { get; private set; }
    public long Seq { get; private set; }
    public string SenderId { get; private set; } = "";
    public string Text { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
}
