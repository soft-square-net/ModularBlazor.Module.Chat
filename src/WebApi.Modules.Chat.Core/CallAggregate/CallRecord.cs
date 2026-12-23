namespace soft.square.net.WebApi.Modules.Chat.Core.CallAggregate;

/// <summary>
/// One group call of a group or channel (T7), kept for the call history. The media server reports it through its webhook:
/// the room starts, people join, the room ends. No media and no content is stored, only who started it and for how long.
/// </summary>
public sealed class CallRecord : AggregateRoot<int>, ITenantOwned
{
    private CallRecord() { } // EF Core

    public CallRecord(int conversationId, DateTimeOffset startedAt)
    {
        ConversationId = conversationId;
        StartedAt = startedAt;
    }

    public string TenantId { get; set; } = "";
    public int ConversationId { get; private set; }

    /// <summary>The first person who joined.</summary>
    public string? StartedBy { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }

    /// <summary>The most people in the room at once.</summary>
    public int Peak { get; private set; }

    /// <summary>People in the room now, counted from the join and leave events (the media server's own count in its webhook is not reliable).</summary>
    public int Present { get; private set; }

    public void Joined(string userId, int reported)
    {
        StartedBy ??= userId;
        Present++;
        var now = Math.Max(Present, reported);
        if (now > Peak) Peak = now;
    }

    public void Left() { if (Present > 0) Present--; }

    public void Ended(DateTimeOffset at) => EndedAt ??= at < StartedAt ? StartedAt : at;
}

public sealed class OpenCallSpec : SingleResultSpecification<CallRecord>
{
    public OpenCallSpec(int conversationId) => Query.Where(c => c.ConversationId == conversationId && c.EndedAt == null).OrderByDescending(c => c.Id);
}

public sealed class CallsOfSpec : Specification<CallRecord>
{
    public CallsOfSpec(int conversationId, int take) => Query.Where(c => c.ConversationId == conversationId).OrderByDescending(c => c.Id).Take(take);
}

/// <summary>
/// One group call of an external chat (T8), kept in BOTH organisations. The host organisation (the one with the smaller tenant id) learns of it
/// from the media server's webhook and, when the room ends, hands the finished record to the other organisation, which keeps its own copy
/// (<see cref="Hosted"/> false). Only who started it, when, for how long and the most people at once: no media and no content.
/// </summary>
public sealed class PairCallRecord : AggregateRoot<int>, ITenantOwned
{
    public const int NameMaxLength = 100;
    public const int IdentityMaxLength = 300;

    private PairCallRecord() { } // EF Core

    public PairCallRecord(string pairId, bool hosted, DateTimeOffset startedAt)
    {
        PairId = pairId;
        Hosted = hosted;
        StartedAt = startedAt;
    }

    public string TenantId { get; set; } = "";
    public string PairId { get; private set; } = "";

    /// <summary>True in the organisation whose media-server webhook saw the call; false for the copy the host handed over.</summary>
    public bool Hosted { get; private set; }

    /// <summary>The media-server identity (<c>tenant:user</c>) of the first person who joined.</summary>
    public string? StartedBy { get; private set; }
    public string? StartedByName { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? EndedAt { get; private set; }
    public int Peak { get; private set; }
    public int Present { get; private set; }

    /// <summary>True on the host's record of a finished call that the other organisation does not have yet; the outbox job keeps trying.</summary>
    public bool HandoverPending { get; private set; }

    public void Joined(string identity, string? name, int reported)
    {
        if (StartedBy is null)
        {
            StartedBy = identity.Length > IdentityMaxLength ? identity[..IdentityMaxLength] : identity;
            var clean = name?.Trim();
            StartedByName = string.IsNullOrEmpty(clean) ? null : clean.Length > NameMaxLength ? clean[..NameMaxLength] : clean;
        }
        Present++;
        var now = Math.Max(Present, reported);
        if (now > Peak) Peak = now;
    }

    public void Left() { if (Present > 0) Present--; }

    public void Ended(DateTimeOffset at)
    {
        if (EndedAt is null && Hosted) HandoverPending = true;
        EndedAt ??= at < StartedAt ? StartedAt : at;
    }

    public void HandedOver() => HandoverPending = false;

    /// <summary>The copy kept by the other organisation, from what the host reported.</summary>
    public static PairCallRecord Copy(string pairId, string? startedBy, string? startedByName, DateTimeOffset startedAt, DateTimeOffset? endedAt, int peak)
    {
        var copy = new PairCallRecord(pairId, hosted: false, startedAt) { Peak = Math.Clamp(peak, 0, 10_000) };
        if (startedBy is { Length: > 0 }) copy.Joined(startedBy, startedByName, 0);
        copy.Present = 0;
        if (endedAt is { } end) copy.Ended(end);
        return copy;
    }
}

public sealed class PendingHandoverSpec : Specification<PairCallRecord>
{
    public PendingHandoverSpec(int take) => Query.Where(c => c.Hosted && c.HandoverPending).OrderBy(c => c.Id).Take(take);
}

public sealed class OpenPairCallSpec : SingleResultSpecification<PairCallRecord>
{
    public OpenPairCallSpec(string pairId) => Query.Where(c => c.PairId == pairId && c.Hosted && c.EndedAt == null).OrderByDescending(c => c.Id);
}

public sealed class PairCallsOfSpec : Specification<PairCallRecord>
{
    public PairCallsOfSpec(string pairId, int take) => Query.Where(c => c.PairId == pairId).OrderByDescending(c => c.Id).Take(take);
}
