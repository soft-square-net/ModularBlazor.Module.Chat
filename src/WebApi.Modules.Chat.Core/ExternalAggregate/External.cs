using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using System.Text.RegularExpressions;

namespace soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;

/// <summary>
/// A person's chat settings in their own tenant: whether other tenants may find them, and the handle (a username) they are
/// found by. Nobody is discoverable until they choose to be. The handle is lower case: letters, digits, dot, dash and underscore.
/// </summary>
public sealed partial class ChatProfile : AggregateRoot<int>, ITenantOwned
{
    public const int HandleMaxLength = 30;
    public const int HandleMinLength = 3;

    private ChatProfile() { } // EF Core

    public ChatProfile(string userId) => UserId = userId;

    public string TenantId { get; set; } = "";
    public string UserId { get; private set; } = "";
    public string Handle { get; private set; } = "";
    public bool Discoverable { get; private set; }

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]*$")]
    private static partial Regex HandlePattern();

    public static string NormalizeHandle(string? handle) => (handle ?? "").Trim().TrimStart('@').ToLowerInvariant();

    public static bool IsValidHandle(string handle) =>
        handle.Length is >= HandleMinLength and <= HandleMaxLength && HandlePattern().IsMatch(handle);

    /// <summary>Choosing to be found needs a handle; a handle alone does nothing while <paramref name="discoverable"/> is false.</summary>
    public void Set(string? handle, bool discoverable)
    {
        var clean = NormalizeHandle(handle);
        if (clean.Length > 0 && !IsValidHandle(clean))
            throw new DomainException($"A handle is {HandleMinLength} to {HandleMaxLength} characters: lower-case letters, digits, dot, dash or underscore.");
        if (discoverable && clean.Length == 0) throw new DomainException("Choose a handle to be found by.");
        Handle = clean;
        Discoverable = discoverable;
    }
}

public enum ExternalMode { Open = 0, AllowList = 1, DenyList = 2 }

/// <summary>
/// The tenant's rule for chats with other tenants (one row). Off until an administrator turns it on. With a list, the
/// other tenant's id must be on it (allow) or must not be (deny). Needed on both sides: a chat works only while both tenants allow it.
/// </summary>
public sealed class ExternalPolicy : AggregateRoot<int>, ITenantOwned
{
    public const int ListMaxLength = 1500;

    public string TenantId { get; set; } = "";
    public bool Enabled { get; private set; }
    public ExternalMode Mode { get; private set; }

    /// <summary>Audio and video calls with people of other organisations (T5b). Off until an administrator turns it on; needed on both sides.</summary>
    public bool AllowCalls { get; private set; }

    /// <summary>Group calls with people of other organisations, in the room of an external chat (T8). Off until an administrator turns it on; needed on both sides, besides "allow chats".</summary>
    public bool AllowGroupCalls { get; private set; }

    /// <summary>Tenant ids, comma separated.</summary>
    public string TenantsCsv { get; private set; } = "";

    public IReadOnlyList<string> Tenants => TenantsCsv.Length == 0 ? [] : TenantsCsv.Split(',');

    public void Set(bool enabled, ExternalMode mode, IEnumerable<string>? tenants, bool allowCalls = false, bool allowGroupCalls = false)
    {
        var list = (tenants ?? []).Select(t => t.Trim().ToLowerInvariant()).Where(t => t.Length > 0).Distinct().Order(StringComparer.Ordinal).ToList();
        var csv = string.Join(',', list);
        if (csv.Length > ListMaxLength) throw new DomainException("The tenant list is too long.");
        Enabled = enabled;
        AllowCalls = allowCalls;
        AllowGroupCalls = allowGroupCalls;
        Mode = mode;
        TenantsCsv = csv;
    }

    public bool Allows(string otherTenantId)
    {
        if (!Enabled) return false;
        var listed = Tenants.Contains(otherTenantId.Trim().ToLowerInvariant());
        return Mode switch { ExternalMode.AllowList => listed, ExternalMode.DenyList => !listed, _ => true };
    }

    public static bool Allows(ExternalPolicy? policy, string otherTenantId) => policy?.Allows(otherTenantId) == true;

    public static bool AllowsCalls(ExternalPolicy? policy, string otherTenantId) => policy?.Allows(otherTenantId) == true && policy.AllowCalls;

    public static bool AllowsGroupCalls(ExternalPolicy? policy, string otherTenantId) => policy?.Allows(otherTenantId) == true && policy.AllowGroupCalls;
}

public enum InvitationDirection { Incoming = 0, Outgoing = 1 }

public enum InvitationStatus { Pending = 0, Accepted = 1, Declined = 2, Blocked = 3 }

/// <summary>
/// One side's record of an invitation to chat with a person of another tenant. The invitee holds an Incoming one; the
/// inviter holds an Outgoing one that stays "pending" (never "declined": a decline reads like no answer) and, when no
/// reachable person was found, has no <see cref="OtherUserId"/>. Both records share <see cref="PairId"/>. Pending ones lapse after 14 days.
/// </summary>
public sealed class ExternalInvitation : AggregateRoot<int>, ITenantOwned
{
    public const int NoteMaxLength = 200;
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    private ExternalInvitation() { } // EF Core

    public static ExternalInvitation Outgoing(string pairId, string fromUser, string? toTenant, string? toUser, string note, DateTimeOffset now) =>
        new() { PairId = pairId, Direction = InvitationDirection.Outgoing, LocalUserId = fromUser, OtherTenantId = toTenant ?? "", OtherUserId = toUser ?? "", Note = CleanNote(note), CreatedAt = now };

    public static ExternalInvitation Incoming(string pairId, string toUser, string fromTenant, string fromUser, string fromName, string note, DateTimeOffset now) =>
        new()
        {
            PairId = pairId, Direction = InvitationDirection.Incoming, LocalUserId = toUser, OtherTenantId = fromTenant, OtherUserId = fromUser,
            OtherName = fromName.Length > Conversation.TitleMaxLength ? fromName[..Conversation.TitleMaxLength] : fromName, Note = CleanNote(note), CreatedAt = now,
        };

    public string TenantId { get; set; } = "";
    public string PairId { get; private set; } = "";
    public InvitationDirection Direction { get; private set; }
    public string LocalUserId { get; private set; } = "";
    public string OtherTenantId { get; private set; } = "";
    public string OtherUserId { get; private set; } = "";
    public string OtherName { get; private set; } = "";
    public string Note { get; private set; } = "";
    public InvitationStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? RespondedAt { get; private set; }

    public bool IsExpired(DateTimeOffset now) => Status == InvitationStatus.Pending && now - CreatedAt > Lifetime;

    public bool IsOpen(DateTimeOffset now) => Status == InvitationStatus.Pending && !IsExpired(now);

    /// <summary>A note has no links: an invitation is the first contact between strangers.</summary>
    public static string CleanNote(string? note)
    {
        var clean = note?.Trim() ?? "";
        if (clean.Length > NoteMaxLength) throw new DomainException($"The note is at most {NoteMaxLength} characters.");
        if (clean.Contains("://", StringComparison.Ordinal) || clean.Contains("www.", StringComparison.OrdinalIgnoreCase))
            throw new DomainException("An invitation cannot contain links.");
        return clean;
    }

    public void Accept(DateTimeOffset now) => Respond(InvitationStatus.Accepted, now);

    public void Decline(DateTimeOffset now) => Respond(InvitationStatus.Declined, now);

    public void Block(DateTimeOffset now) => Respond(InvitationStatus.Blocked, now);

    private void Respond(InvitationStatus status, DateTimeOffset now)
    {
        if (Direction != InvitationDirection.Incoming) throw new DomainException("Only the invited person can answer an invitation.");
        if (!IsOpen(now)) throw new DomainException("This invitation is no longer open.");
        Status = status;
        RespondedAt = now;
    }

    /// <summary>Outgoing side: the invitee accepted.</summary>
    public void Accepted(string tenantId, string userId, string name, DateTimeOffset now)
    {
        if (Direction != InvitationDirection.Outgoing || Status != InvitationStatus.Pending) throw new DomainException("This invitation is no longer open.");
        OtherTenantId = tenantId;
        OtherUserId = userId;
        OtherName = name.Length > Conversation.TitleMaxLength ? name[..Conversation.TitleMaxLength] : name;
        Status = InvitationStatus.Accepted;
        RespondedAt = now;
    }
}

/// <summary>A person this user will never get an invitation from again (silently refused).</summary>
public sealed class ExternalBlock : AggregateRoot<int>, ITenantOwned
{
    private ExternalBlock() { } // EF Core

    public ExternalBlock(string userId, string blockedTenantId, string blockedUserId, DateTimeOffset now)
    {
        UserId = userId;
        BlockedTenantId = blockedTenantId;
        BlockedUserId = blockedUserId;
        CreatedAt = now;
    }

    public string TenantId { get; set; } = "";
    public string UserId { get; private set; } = "";
    public string BlockedTenantId { get; private set; } = "";
    public string BlockedUserId { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
}

public enum GuestDirection { Outgoing = 0, Incoming = 1 }

public enum GuestStatus { Pending = 0, Accepted = 1, Declined = 2, Removed = 3 }

/// <summary>
/// A colleague of one organisation added to the group call of an external pair (T8). Each organisation keeps its own rows:
/// <b>Outgoing</b> = a colleague of ours that our pair member proposed; <b>Incoming</b> = a colleague of the other organisation
/// that their pair member proposed. A colleague is in the call only after the pair member of the other side accepted, so nobody
/// is shown to an organisation without a person of that organisation agreeing.
/// </summary>
public sealed class ExternalCallGuest : AggregateRoot<int>, ITenantOwned
{
    public const int PerPair = 10;
    public const int PerRequest = 5;
    public const int NameMaxLength = 100;
    public const int UserIdMaxLength = 128;

    private ExternalCallGuest() { } // EF Core

    public ExternalCallGuest(string pairId, GuestDirection direction, string userId, string name, DateTimeOffset now)
    {
        PairId = pairId;
        Direction = direction;
        UserId = userId;
        var clean = name.Trim();
        Name = clean.Length == 0 ? userId : clean.Length > NameMaxLength ? clean[..NameMaxLength] : clean;
        CreatedAt = now;
    }

    public string TenantId { get; set; } = "";
    public string PairId { get; private set; } = "";
    public GuestDirection Direction { get; private set; }

    /// <summary>The colleague's id in their own organisation (ours for Outgoing, theirs for Incoming).</summary>
    public string UserId { get; private set; } = "";

    public string Name { get; private set; } = "";
    public GuestStatus Status { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? RespondedAt { get; private set; }

    /// <summary>The pair member of this side answers a proposal of the other organisation.</summary>
    public void Answer(bool accept, DateTimeOffset now)
    {
        if (Direction != GuestDirection.Incoming) throw new DomainException("Only the other organisation's proposal is answered here.");
        Settle(accept, now);
    }

    /// <summary>The other organisation told us its answer about our colleague.</summary>
    public void Answered(bool accepted, DateTimeOffset now)
    {
        if (Direction != GuestDirection.Outgoing) throw new DomainException("This proposal is not ours.");
        Settle(accepted, now);
    }

    /// <summary>Either pair member takes a colleague out of the call (a proposal still waiting is withdrawn). The colleague gets no new token; one already handed out lapses with its time.</summary>
    public void Remove(DateTimeOffset now)
    {
        if (Status is not (GuestStatus.Pending or GuestStatus.Accepted)) throw new DomainException("This colleague is not in the call.");
        Status = GuestStatus.Removed;
        RespondedAt = now;
    }

    private void Settle(bool accept, DateTimeOffset now)
    {
        if (Status != GuestStatus.Pending) throw new DomainException("This request has been answered already.");
        Status = accept ? GuestStatus.Accepted : GuestStatus.Declined;
        RespondedAt = now;
    }
}

