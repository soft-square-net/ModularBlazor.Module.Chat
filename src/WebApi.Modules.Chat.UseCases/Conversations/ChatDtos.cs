using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

public sealed record MemberDto(string UserId, string DisplayName, string Role);

/// <summary>A conversation as one member sees it; <see cref="Unread"/> and <see cref="MyLastReadSeq"/> are theirs.</summary>
public sealed record ConversationDto(
    int Id, string Kind, string? Title, IReadOnlyList<MemberDto> Members, long LastSeq,
    DateTimeOffset? LastMessageAt, string LastMessagePreview, long MyLastReadSeq, long Unread, string? PeerName = null, long PeerLastReadSeq = 0)
{
    public static ConversationDto From(Conversation c, string me, IReadOnlyDictionary<string, string> names) =>
        new(c.Id, c.Kind.ToString().ToLowerInvariant(), c.Title,
            [.. c.Members.Select(m => new MemberDto(m.UserId, names.GetValueOrDefault(m.UserId, m.UserId), m.Role.ToString().ToLowerInvariant()))],
            c.LastSeq, c.LastMessageAt, c.LastMessagePreview, c.MemberOf(me)?.LastReadSeq ?? 0, c.UnreadFor(me), c.PeerName,
            c.Kind == ConversationKind.Direct ? c.Members.FirstOrDefault(m => m.UserId != me)?.LastReadSeq ?? 0 : 0);
}

/// <summary>A deleted message keeps its number and sender but has no text (<see cref="Deleted"/>).</summary>
public sealed record MessageDto(long Id, int ConversationId, long Seq, string SenderId, string Text, DateTimeOffset CreatedAt,
    DateTimeOffset? EditedAt, bool Deleted, IReadOnlyList<string> MentionIds, IReadOnlyList<MessageAttachment> Attachments)
{
    public static MessageDto From(Message m) => new(m.Id, m.ConversationId, m.Seq, m.SenderId, m.Text, m.CreatedAt, m.EditedAt, m.IsDeleted, m.Mentions, m.Attachments);
}

/// <summary>An open channel, as the channel directory shows it.</summary>
public sealed record ChannelDto(int Id, string Title, int MemberCount, bool Joined);

/// <summary>A search hit: the message and the conversation it is in.</summary>
public sealed record MessageHit(int ConversationId, long Seq, string SenderId, string Text, DateTimeOffset CreatedAt);

/// <summary>Messages oldest first. <see cref="HasMore"/>: more exist (older ones, or newer ones after an "after" request).</summary>
public sealed record MessagePage(IReadOnlyList<MessageDto> Items, bool HasMore);

/// <summary>A member of the tenant a chat can be started with.</summary>
public sealed record PersonDto(string UserId, string DisplayName);
