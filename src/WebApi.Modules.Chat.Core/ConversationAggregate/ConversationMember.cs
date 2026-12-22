namespace soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

/// <summary>One user in a conversation, and how far they have read it.</summary>
public sealed class ConversationMember : EntityBase<int>, ITenantOwned
{
    private ConversationMember() { } // EF Core

    internal ConversationMember(string userId, MemberRole role, DateTimeOffset joinedAt)
    {
        UserId = userId;
        Role = role;
        JoinedAt = joinedAt;
    }

    public string TenantId { get; set; } = "";
    public int ConversationId { get; private set; }
    public string UserId { get; private set; } = "";
    public MemberRole Role { get; private set; }
    public DateTimeOffset JoinedAt { get; private set; }

    /// <summary>The number of the last message this member has read; unread = the conversation's last number minus this.</summary>
    public long LastReadSeq { get; private set; }

    internal void Promote() => Role = MemberRole.Owner;

    internal void ReadUpTo(long seq)
    {
        if (seq > LastReadSeq) LastReadSeq = seq;
    }
}
