namespace soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

/// <summary>External: a direct chat with a person of another tenant (each tenant keeps its own copy). Direct: two people. Group: private, by invitation of its owner. Channel: open, any member of the tenant may join.</summary>
public enum ConversationKind { Direct = 0, Group = 1, Channel = 2, External = 3 }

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
    public const int MaxMentions = 10;
    public const int MaxAttachments = 5;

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

    /// <summary>Data layer only: puts back the clear preview after reading a sealed row.</summary>
    public void UseClearPreview(string preview) => LastMessagePreview = preview;

    /// <summary>External chats only: the other person's tenant, id and display name (a snapshot, as they gave it at invitation).</summary>
    public string? PeerTenantId { get; private set; }
    public string? PeerUserId { get; private set; }
    public string? PeerName { get; private set; }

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

    /// <summary>
    /// A chat with a person of another tenant, made when an invitation is accepted. Both tenants make their copy with the
    /// same <paramref name="pairId"/>, so the key matches. Only the local user is a member; the peer is not a member of this tenant.
    /// </summary>
    public static Conversation StartExternal(string local, string pairId, string peerTenantId, string peerUserId, string peerName, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(local) || string.IsNullOrWhiteSpace(pairId) || string.IsNullOrWhiteSpace(peerTenantId) || string.IsNullOrWhiteSpace(peerUserId))
            throw new DomainException("An external chat needs both people and their tenants.");
        var name = peerName?.Trim() ?? "";
        var chat = new Conversation
        {
            Kind = ConversationKind.External, Key = ExternalKey(pairId), CreatedBy = local, CreatedAt = now,
            PeerTenantId = peerTenantId, PeerUserId = peerUserId, PeerName = name.Length > TitleMaxLength ? name[..TitleMaxLength] : name,
        };
        chat._members.Add(new ConversationMember(local, MemberRole.Member, now));
        return chat;
    }

    /// <summary>The sender of messages a workflow or the system writes into a channel or group (no person).</summary>
    public const string SystemSenderId = "system";

    /// <summary>
    /// A message from the system (for example an Elsa workflow: "Post X was published"): only into a channel or group, never a
    /// direct or external chat. It takes the next number and counts as unread for every member; nobody's read position moves.
    /// </summary>
    public Message PostSystem(string text, DateTimeOffset now)
    {
        if (Kind is not (ConversationKind.Channel or ConversationKind.Group)) throw new DomainException("The system writes only into channels and groups.");
        var clean = text?.Trim() ?? "";
        if (clean.Length is 0 or > TextMaxLength) throw new DomainException($"A message is 1 to {TextMaxLength} characters.");
        LastSeq++;
        LastMessageAt = now;
        LastMessagePreview = Preview(clean);
        return new Message(Id, LastSeq, SystemSenderId, clean, now, [], []);
    }

    public static string ExternalKey(string pairId) => $"x:{pairId}";

    /// <summary>
    /// A message (or a later change to it) from the other tenant's copy, identified by <paramref name="externalId"/>: a new one
    /// takes the next number; one already here has its text or removal applied, so a repeated delivery changes nothing.
    /// <paramref name="existing"/> is the stored message with that id, if any. Returns the message to save.
    /// </summary>
    public Message ReceiveExternal(Message? existing, string externalId, string text, bool deleted, DateTimeOffset createdAt, DateTimeOffset now)
    {
        if (Kind != ConversationKind.External) throw new DomainException("Only an external chat takes messages from another tenant.");
        if (existing is not null)
        {
            existing.ApplyRemote(text, deleted, now);
            MessageChanged(existing);
            return existing;
        }
        var clean = text?.Trim() ?? "";
        if (!deleted && (clean.Length == 0 || clean.Length > TextMaxLength)) throw new DomainException($"A message is 1 to {TextMaxLength} characters.");
        LastSeq++;
        LastMessageAt = now;
        LastMessagePreview = deleted ? "" : Preview(clean);
        var message = new Message(Id, LastSeq, PeerUserId!, deleted ? "" : clean, createdAt, [], []);
        message.MakeExternal(externalId, delivered: true);
        if (deleted) message.ApplyRemote("", true, now);
        return message;
    }

    /// <summary>An open channel of the tenant: the creator owns it; others join on their own.</summary>
    public static Conversation CreateChannel(string creator, string title, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(creator)) throw new DomainException("A channel needs its creator.");
        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > TitleMaxLength)
            throw new DomainException($"A channel needs a title (at most {TitleMaxLength} characters).");
        var chat = new Conversation { Kind = ConversationKind.Channel, Title = title.Trim(), Key = $"c:{Guid.NewGuid():N}", CreatedBy = creator, CreatedAt = now };
        chat._members.Add(new ConversationMember(creator, MemberRole.Owner, now));
        return chat;
    }

    /// <summary>A member of the tenant joins an open channel (again is fine).</summary>
    public void Join(string userId, DateTimeOffset now)
    {
        if (Kind != ConversationKind.Channel) throw new DomainException("Only an open channel can be joined; a group is by invitation.");
        AddMemberCore(userId, now);
    }

    /// <summary>The owner adds people to a group or a channel. Direct chats keep their two people.</summary>
    public void AddMembers(string by, IEnumerable<string> userIds, DateTimeOffset now)
    {
        if (Kind is ConversationKind.Direct or ConversationKind.External) throw new DomainException("A direct chat has exactly two people.");
        if (MemberOf(by)?.Role != MemberRole.Owner) throw new DomainException("Only the owner can add members.");
        foreach (var id in userIds.Distinct(StringComparer.Ordinal)) AddMemberCore(id, now);
    }

    private void AddMemberCore(string userId, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(userId)) throw new DomainException("Choose a person.");
        if (HasMember(userId)) return;
        if (_members.Count >= MaxGroupMembers) throw new DomainException($"A conversation has at most {MaxGroupMembers} members.");
        _members.Add(new ConversationMember(userId, MemberRole.Member, now));
    }

    /// <summary>
    /// A member leaves a group or channel; their messages stay. When the owner leaves, the longest-standing member
    /// becomes owner. Returns the removed member (to delete its row), or null if they were not a member.
    /// </summary>
    public ConversationMember? Leave(string userId)
    {
        if (Kind is ConversationKind.Direct or ConversationKind.External) throw new DomainException("You cannot leave a direct chat.");
        var member = MemberOf(userId);
        if (member is null) return null;
        _members.Remove(member);
        if (member.Role == MemberRole.Owner && _members.Count > 0 && _members.All(m => m.Role != MemberRole.Owner))
            _members.OrderBy(m => m.JoinedAt).ThenBy(m => m.UserId, StringComparer.Ordinal).First().Promote();
        return member;
    }

    /// <summary>Keeps the list preview right when the newest message is edited or removed.</summary>
    public void MessageChanged(Message message)
    {
        if (message.Seq == LastSeq) LastMessagePreview = message.IsDeleted ? "" : Preview(message.Text.Trim());
    }

    public ConversationMember? MemberOf(string userId) => _members.Find(m => m.UserId == userId);

    public bool HasMember(string userId) => MemberOf(userId) is not null;

    /// <summary>Adds the sender's message as the next number; the sender has read up to it.</summary>
    public Message Post(string sender, string text, DateTimeOffset now, IEnumerable<string>? mentions = null, IEnumerable<MessageAttachment>? attachments = null)
    {
        var member = MemberOf(sender) ?? throw new DomainException("Only a member can write in a conversation.");
        var clean = text?.Trim() ?? "";
        var files = ValidAttachments(attachments);
        if (clean.Length == 0 && files.Count == 0) throw new DomainException("A message cannot be empty.");
        if (clean.Length > TextMaxLength) throw new DomainException($"A message is at most {TextMaxLength} characters.");

        if (Kind == ConversationKind.External && (files.Count > 0 || clean.Length == 0))
            throw new DomainException("A chat with another organisation carries text only.");

        LastSeq++;
        LastMessageAt = now;
        LastMessagePreview = Preview(clean.Length > 0 ? clean : "\U0001F4CE " + files[0].Name);
        member.ReadUpTo(LastSeq);
        var message = new Message(Id, LastSeq, sender, clean, now, ValidMentions(mentions, sender), files);
        if (Kind == ConversationKind.External) message.MakeExternal(Guid.NewGuid().ToString("N"), delivered: false);
        return message;
    }

    /// <summary>At most <see cref="MaxAttachments"/> files, each with an id and a name (names cut to 120 characters).</summary>
    public static IReadOnlyList<MessageAttachment> ValidAttachments(IEnumerable<MessageAttachment>? attachments)
    {
        var list = (attachments ?? []).ToList();
        if (list.Count > MaxAttachments) throw new DomainException($"A message has at most {MaxAttachments} files.");
        if (list.Any(a => string.IsNullOrWhiteSpace(a.FileId) || a.FileId.Length > 40 || string.IsNullOrWhiteSpace(a.Name))) throw new DomainException("A file needs an id and a name.");
        return [.. list.DistinctBy(a => a.FileId).Select(a => a with { Name = a.Name.Trim().Length > 120 ? a.Name.Trim()[..120] : a.Name.Trim(), ContentType = a.ContentType is { Length: <= 100 } t ? t : "" })];
    }

    /// <summary>Moves the member's read position forward (never back, never past the last message).</summary>
    public void MarkRead(string userId, long seq)
    {
        var member = MemberOf(userId) ?? throw new DomainException("Only a member can read a conversation.");
        member.ReadUpTo(Math.Min(seq, LastSeq));
    }

    /// <summary>The mentioned users that are members (others are dropped), at most <see cref="MaxMentions"/>, never the sender.</summary>
    public IReadOnlyList<string> ValidMentions(IEnumerable<string>? mentions, string? sender = null) =>
        [.. (mentions ?? []).Where(m => m != sender && HasMember(m)).Distinct(StringComparer.Ordinal).Take(MaxMentions)];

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
