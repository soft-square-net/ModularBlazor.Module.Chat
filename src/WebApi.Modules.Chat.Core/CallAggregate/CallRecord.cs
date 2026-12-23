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
