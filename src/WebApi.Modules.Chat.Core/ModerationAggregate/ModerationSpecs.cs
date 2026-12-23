using Ardalis.Specification;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

namespace soft.square.net.WebApi.Modules.Chat.Core.ModerationAggregate;

public sealed class ReportsSpec : Specification<MessageReport>
{
    public ReportsSpec(string? status, int take) => Query.Where(r => status == null || r.Status == status).OrderByDescending(r => r.Id).Take(take);
}

public sealed class ReportByIdSpec : SingleResultSpecification<MessageReport>
{
    public ReportByIdSpec(int id) => Query.Where(r => r.Id == id);
}

/// <summary>Has this person already reported this message?</summary>
public sealed class ReportOfSpec : SingleResultSpecification<MessageReport>
{
    public ReportOfSpec(string reporterId, int conversationId, long seq) =>
        Query.Where(r => r.ReporterId == reporterId && r.ConversationId == conversationId && r.Seq == seq);
}

/// <summary>Every report of one message (by any person).</summary>
public sealed class ReportsOfMessageSpec : Specification<MessageReport>
{
    public ReportsOfMessageSpec(int conversationId, long seq) => Query.Where(r => r.ConversationId == conversationId && r.Seq == seq);
}

/// <summary>A person's own reports, newest first, so they can see what became of them.</summary>
public sealed class ReportsOfReporterSpec : Specification<MessageReport>
{
    public ReportsOfReporterSpec(string reporterId, int take) => Query.Where(r => r.ReporterId == reporterId).AsNoTracking().OrderByDescending(r => r.Id).Take(take);
}

/// <summary>Every message of a conversation, oldest first, for a moderator's audited export of a held chat.</summary>
public sealed class AllMessagesOfConversationSpec : Specification<Message>
{
    public AllMessagesOfConversationSpec(int conversationId, int take) =>
        Query.Where(m => m.ConversationId == conversationId).AsNoTracking().OrderBy(m => m.Seq).Take(take);
}

public sealed class ActiveHoldsSpec : Specification<LegalHold>
{
    public ActiveHoldsSpec() => Query.Where(h => h.ReleasedAt == null).OrderByDescending(h => h.Id);
}

public sealed class HoldsSpec : Specification<LegalHold>
{
    public HoldsSpec(int take) => Query.OrderByDescending(h => h.Id).Take(take);
}

public sealed class HoldByIdSpec : SingleResultSpecification<LegalHold>
{
    public HoldByIdSpec(int id) => Query.Where(h => h.Id == id);
}

public sealed class AuditSpec : Specification<AuditEntry>
{
    public AuditSpec(int take) => Query.OrderByDescending(a => a.Id).Take(take);
}

public sealed class PendingErasuresSpec : Specification<EraseRequest>
{
    public PendingErasuresSpec() => Query.Where(r => r.CompletedAt == null).OrderBy(r => r.Id);
}

public sealed class PendingErasureOfSpec : SingleResultSpecification<EraseRequest>
{
    public PendingErasureOfSpec(string userId) => Query.Where(r => r.UserId == userId && r.CompletedAt == null);
}
