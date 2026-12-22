namespace soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

public enum ConversationKind { Direct = 0, Group = 1 }

public enum MemberRole { Member = 0, Owner = 1 }

/// <summary>
/// A conversation of one tenant: a direct chat between two users or a private group. It owns its members and numbers
/// its messages (<see cref="LastSeq"/>), so the order of messages and every read position are counters, never clocks.
/// Rules live here and throw <see cref="DomainException"/> (the endpoints answer 409). The text of a message is free
/// Unicode: Arabic, English or both in one message, emoji included; it is stored as typed.
/// </summary>
public sealed class Conversation : AggregateRoot<int>, ITenantOwned
{
    public const int TitleMaxLength = 120;
    /// <summary>2000 characters: a bounded string column on every database engine (Oracle: NVARCHAR2(2000)).</summary>
    public const int TextMaxLength = 2000;
    public const int PreviewLength = 100;
    public const int MaxGroupMembers = 200;
    public const int KeyMaxLength = 300;

    private readonly List<ConversationMember> _members = [];

    private Conversation() { } // EF Core

    /// <summary>Set by the platform's TenantDbContext when the conversation is saved.</summary>
    public string TenantId { get; set; } = "";
    public ConversationKind Kind { get; private set; }
    public string? Title { get; private set; }

    /// <summary>Unique per tenant: <c>d:{lower id}|{higher id}</c> for a direct chat (one per pair), <c>g:{guid}</c> for a group.</summary>
    public string Key { get; private set; } = "";
    public string CreatedBy { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>The number of the last message (0: none). A concurrency token: two senders cannot take the same number.</summary>
    public long LastSeq { get; private set; }
    public DateTimeOffset? LastMessageAt { get; private set; }
    public string LastMessagePreview { get; private set; } = "";

    public IReadOnlyList<ConversationMember> Members => _members;

    public static string DirectKey(string userA, string userB) =>
        string.CompareOrdinal(userA, userB) <= 0 ? $"d:{userA}|{userB}" : $"d:{userB}|{userA}";

    public static Conversation StartDirect(string me, string other, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(me) || string.IsNullOrWhiteSpace(other)) throw new DomainException("A chat needs two people.");
        if (string.Equals(me, other, StringComparison.Ordinal)) throw new DomainException("You cannot chat with yourself.");
        var chat = new Conversation { Kind = ConversationKind.Direct, Key = DirectKey(me, other), CreatedBy = me, CreatedAt = now };
        chat._members.Add(new ConversationMember(me, MemberRole.Member, now));
        chat._members.Add(new ConversationMember(other, MemberRole.Member, now));
        return chat;
    }

    public static Conversation CreateGroup(string creator, string title, IEnumerable<string> others, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(creator)) throw new DomainException("A group needs its creator.");
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > TitleMaxLength)
            throw new DomainException($"A group needs a title (at most {TitleMaxLength} characters).");
        var people = others.Where(o => !string.IsNullOrWhiteSpace(o) && o != creator).Distinct(StringComparer.Ordinal).ToList();
        if (people.Count == 0) throw new DomainException("A group needs at least one other member.");
        if (people.Count + 1 > MaxGroupMembers) throw new DomainException($"A group has at most {MaxGroupMembers} members.");

        var chat = new Conversation
        {
            Kind = ConversationKind.Group, Title = title.Trim(), Key = $"g:{Guid.NewGuid():N}", CreatedBy = creator, CreatedAt = now,
        };
        chat._members.Add(new ConversationMember(creator, MemberRole.Owner, now));
        foreach (var person in people) chat._members.Add(new ConversationMember(person, MemberRole.Member, now));
        return chat;
    }

    public ConversationMember? MemberOf(string userId) => _members.Find(m => m.UserId == userId);

    public bool HasMember(string userId) => MemberOf(userId) is not null;

    /// <summary>Adds the sender's message as the next number; the sender has read up to it.</summary>
    public Message Post(string sender, string text, DateTimeOffset now)
    {
        var member = MemberOf(sender) ?? throw new DomainException("Only a member can write in a conversation.");
        var clean = text?.Trim() ?? "";
        if (clean.Length == 0) throw new DomainException("A message cannot be empty.");
        if (clean.Length > TextMaxLength) throw new DomainException($"A message is at most {TextMaxLength} characters.");

        LastSeq++;
        LastMessageAt = now;
        LastMessagePreview = Preview(clean);
        member.ReadUpTo(LastSeq);
        return new Message(Id, LastSeq, sender, clean, now);
    }

    /// <summary>Moves the member's read position forward (never back, never past the last message).</summary>
    public void MarkRead(string userId, long seq)
    {
        var member = MemberOf(userId) ?? throw new DomainException("Only a member can read a conversation.");
        member.ReadUpTo(Math.Min(seq, LastSeq));
    }

    public long UnreadFor(string userId) => MemberOf(userId) is { } m ? Math.Max(0, LastSeq - m.LastReadSeq) : 0;

    // Whole text elements, so an emoji or a letter with marks is never cut in half.
    private static string Preview(string text)
    {
        var flat = text.ReplaceLineEndings(" ");
        if (flat.Length <= PreviewLength) return flat;
        var end = 0;
        var e = System.Globalization.StringInfo.GetTextElementEnumerator(flat);
        while (e.MoveNext() && e.ElementIndex + e.GetTextElement().Length <= PreviewLength - 1) end = e.ElementIndex + e.GetTextElement().Length;
        return string.Concat(flat.AsSpan(0, end), "…");
    }
}
