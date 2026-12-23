namespace soft.square.net.WebApi.Modules.Chat.Core.ModerationAggregate;

internal static class Text500
{
    public static string Clip(string? value) => (value ?? "").Trim() is { Length: > 500 } clipped ? clipped[..500] : (value ?? "").Trim();
}

public static class ReportReasons
{
    public static readonly string[] All = ["spam", "abuse", "harassment", "illegal", "other"];
}

/// <summary>
/// A member's report of a message. It keeps a copy of the text as it was reported, so editing or deleting it afterwards does
/// not make the report empty. Moderators (permission <c>chat.audit</c>) see the report and the copy, never the whole chat
/// unless they ask for the surrounding messages with a reason, which is audited.
/// </summary>
public sealed class MessageReport : AggregateRoot<int>, ITenantOwned
{
    private MessageReport() { } // EF Core

    public MessageReport(int conversationId, long seq, string senderId, string reporterId, string reason, string? note, string textCopy, DateTimeOffset now)
    {
        if (!ReportReasons.All.Contains(reason)) throw new DomainException("Choose a reason for the report.");
        ConversationId = conversationId;
        Seq = seq;
        SenderId = senderId;
        ReporterId = reporterId;
        Reason = reason;
        Note = Text500.Clip(note);
        TextCopy = textCopy;
        CreatedAt = now;
    }

    public string TenantId { get; set; } = "";
    public int ConversationId { get; private set; }
    public long Seq { get; private set; }
    public string SenderId { get; private set; } = "";
    public string ReporterId { get; private set; } = "";
    public string Reason { get; private set; } = "";
    public string Note { get; private set; } = "";
    public string TextCopy { get; private set; } = "";

    /// <summary>Data layer only: puts back the clear text after reading a sealed row.</summary>
    public void UseClearText(string note, string textCopy)
    {
        Note = note;
        TextCopy = textCopy;
    }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>open, dismissed or removed.</summary>
    public string Status { get; private set; } = "open";
    public string? ResolvedBy { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }
    public string ResolutionNote { get; private set; } = "";

    /// <summary>
    /// What the other organisation's moderators did with the report this person's report was sent to (an external chat):
    /// empty (nothing known), dismissed or removed. It says nothing about who decided.
    /// </summary>
    public string PeerOutcome { get; private set; } = "";

    public bool IsOpen => Status == "open";

    public void RecordPeerOutcome(string outcome)
    {
        if (outcome is not ("dismissed" or "removed")) throw new DomainException("The other organisation dismissed the report or removed the message.");
        PeerOutcome = outcome;
    }

    public void Resolve(string status, string by, string? note, DateTimeOffset now)
    {
        if (status is not ("dismissed" or "removed")) throw new DomainException("A report is dismissed or its message removed.");
        if (!IsOpen) throw new DomainException("This report is already resolved.");
        Status = status;
        ResolvedBy = by;
        ResolvedAt = now;
        ResolutionNote = Text500.Clip(note);
    }
}

/// <summary>
/// Freezes deletion for a person (<see cref="Scope"/> "user": their messages) or a conversation ("conversation"): retention
/// skips it, the people involved cannot edit or delete, moderators cannot remove, and erase requests wait until the hold is released.
/// </summary>
public sealed class LegalHold : AggregateRoot<int>, ITenantOwned
{
    private LegalHold() { } // EF Core

    public LegalHold(string scope, string target, string reason, string createdBy, DateTimeOffset now)
    {
        if (scope is not ("user" or "conversation")) throw new DomainException("A hold is for a user or a conversation.");
        if (string.IsNullOrWhiteSpace(target)) throw new DomainException("Say who or what the hold is for.");
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException("A hold needs a reason.");
        Scope = scope;
        Target = target.Trim();
        Reason = Text500.Clip(reason);
        CreatedBy = createdBy;
        CreatedAt = now;
    }

    public string TenantId { get; set; } = "";
    public string Scope { get; private set; } = "";

    /// <summary>The user id, or the conversation id as text.</summary>
    public string Target { get; private set; } = "";
    public string Reason { get; private set; } = "";
    public string CreatedBy { get; private set; } = "";
    public DateTimeOffset CreatedAt { get; private set; }
    public string? ReleasedBy { get; private set; }
    public DateTimeOffset? ReleasedAt { get; private set; }
    public bool IsActive => ReleasedAt is null;

    public void Release(string by, DateTimeOffset now)
    {
        if (!IsActive) throw new DomainException("This hold is already released.");
        ReleasedBy = by;
        ReleasedAt = now;
    }
}

/// <summary>Who did what to whose data, and why: every moderator read, removal, hold, release and erasure.</summary>
public sealed class AuditEntry : AggregateRoot<long>, ITenantOwned
{
    private AuditEntry() { } // EF Core

    public AuditEntry(string action, string actorId, string target, string? reason, DateTimeOffset now)
    {
        Action = action;
        ActorId = actorId;
        Target = target;
        Reason = Text500.Clip(reason);
        At = now;
    }

    public string TenantId { get; set; } = "";
    public string Action { get; private set; } = "";
    public string ActorId { get; private set; } = "";
    public string Target { get; private set; } = "";
    public string Reason { get; private set; } = "";
    public DateTimeOffset At { get; private set; }
}

/// <summary>
/// A person's request to erase their messages. Done at once where nothing is held; chats under a hold are skipped and the request
/// stays <c>pending</c> until the job finds the hold released.
/// </summary>
public sealed class EraseRequest : AggregateRoot<int>, ITenantOwned
{
    private EraseRequest() { } // EF Core

    public EraseRequest(string userId, DateTimeOffset now)
    {
        UserId = userId;
        RequestedAt = now;
    }

    public string TenantId { get; set; } = "";
    public string UserId { get; private set; } = "";
    public DateTimeOffset RequestedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public int Erased { get; private set; }
    public bool IsPending => CompletedAt is null;

    public void Record(int erased, bool complete, DateTimeOffset now)
    {
        Erased += erased;
        if (complete) CompletedAt = now;
    }
}
