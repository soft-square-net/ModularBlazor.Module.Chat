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
