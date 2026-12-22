namespace soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;

/// <summary>One conversation with its members, tracked (for changing it).</summary>
public sealed class ConversationByIdSpec : SingleResultSpecification<Conversation>
{
    public ConversationByIdSpec(int id) => Query.Where(c => c.Id == id).Include(c => c.Members);
}

/// <summary>The direct chat of a pair (by <see cref="Conversation.DirectKey"/>), tracked.</summary>
public sealed class ConversationByKeySpec : SingleResultSpecification<Conversation>
{
    public ConversationByKeySpec(string key) => Query.Where(c => c.Key == key).Include(c => c.Members);
}

/// <summary>The conversations a user is in, newest first by id, untracked. The handler orders them by activity: a time column cannot be ordered on every engine (SQLite).</summary>
public sealed class ConversationsOfSpec : Specification<Conversation>
{
    public ConversationsOfSpec(string userId) =>
        Query.Where(c => c.Members.Any(m => m.UserId == userId))
            .Include(c => c.Members)
            .OrderByDescending(c => c.Id)
            .AsNoTracking();
}

/// <summary>
/// A page of one conversation's messages, untracked. <paramref name="afterSeq"/>: the messages after that number, oldest
/// first (what a client missed). Otherwise the newest ones before <paramref name="beforeSeq"/> (or the newest of all),
/// newest first: the handler turns them around. One more than <paramref name="take"/> is read, to know whether more exist.
/// </summary>
public sealed class MessagesSpec : Specification<Message>
{
    public MessagesSpec(int conversationId, long? afterSeq, long? beforeSeq, int take)
    {
        Query.Where(m => m.ConversationId == conversationId);
        if (afterSeq is long after) Query.Where(m => m.Seq > after).OrderBy(m => m.Seq);
        else
        {
            if (beforeSeq is long before) Query.Where(m => m.Seq < before);
            Query.OrderByDescending(m => m.Seq);
        }
        Query.Take(take + 1).AsNoTracking();
    }
}

/// <summary>The tenant's open channels, optionally those whose title contains the text, untracked.</summary>
public sealed class ChannelsSpec : Specification<Conversation>
{
    public ChannelsSpec(string? text)
    {
        Query.Where(c => c.Kind == ConversationKind.Channel).Include(c => c.Members);
        var term = text?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(term)) Query.Where(c => c.Title!.ToLower().Contains(term));
        Query.OrderBy(c => c.Title).Take(100).AsNoTracking();
    }
}

/// <summary>One message by its number, tracked (to edit or delete it).</summary>
public sealed class MessageBySeqSpec : SingleResultSpecification<Message>
{
    public MessageBySeqSpec(int conversationId, long seq) => Query.Where(m => m.ConversationId == conversationId && m.Seq == seq);
}

/// <summary>
/// The newest messages, in the given conversations only, whose folded text (<see cref="ArabicText.Normalize"/>)
/// contains the folded term. Deleted messages have no search text, so they are never found.
/// </summary>
public sealed class SearchMessagesSpec : Specification<Message>
{
    public SearchMessagesSpec(IReadOnlyCollection<int> conversationIds, string foldedTerm, int take) =>
        Query.Where(m => conversationIds.Contains(m.ConversationId) && m.SearchText.Contains(foldedTerm))
            .OrderByDescending(m => m.Id).Take(take).AsNoTracking();
}

/// <summary>Messages written before the cutoff that still have their text (oldest numbers first), for the retention job.</summary>
public sealed class MessagesToPurgeSpec : Specification<Message>
{
    public MessagesToPurgeSpec(DateTimeOffset cutoff, int take) =>
        Query.Where(m => m.DeletedAt == null && m.CreatedAt < cutoff).OrderBy(m => m.Id).Take(take);
}

/// <summary>An external chat's message by the id both tenants know it by.</summary>
public sealed class MessageByExternalIdSpec : SingleResultSpecification<Message>
{
    public MessageByExternalIdSpec(int conversationId, string externalId) =>
        Query.Where(m => m.ConversationId == conversationId && m.ExternalId == externalId);
}

/// <summary>Sent messages (and edits, removals) the other tenant has not confirmed yet, oldest first.</summary>
public sealed class PendingExternalMessagesSpec : Specification<Message>
{
    public PendingExternalMessagesSpec(int take) => Query.Where(m => m.PeerPending).OrderBy(m => m.Id).Take(take);
}
