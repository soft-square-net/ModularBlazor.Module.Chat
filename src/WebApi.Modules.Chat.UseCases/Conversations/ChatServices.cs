using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Live;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

/// <summary>Display names of the tenant's members. When the identity service is unavailable, the user id stands in for the name.</summary>
public sealed class ChatNames(IUserNames names)
{
    public async Task<IReadOnlyDictionary<string, string>> ResolveAsync(IEnumerable<string> userIds, CancellationToken ct)
    {
        var ids = userIds.Distinct(StringComparer.Ordinal).Take(IUserNames.MaxIds).ToList();
        if (ids.Count == 0) return new Dictionary<string, string>();
        try
        {
            var found = await names.ResolveAsync(ids, ct);
            return found.ToDictionary(n => n.UserId, n => n.DisplayName, StringComparer.Ordinal);
        }
        catch (UserNamesUnavailableException)
        {
            return ids.ToDictionary(i => i, i => i, StringComparer.Ordinal);
        }
    }
}

/// <summary>
/// Live notices over the platform's live hub, to each member's own topic <c>user:{id}</c> (only that user may subscribe).
/// Best effort and sent after the change is saved: a client that missed one catches up with "messages after {seq}".
/// Absent live hub (a test host): nothing is sent.
/// </summary>
public sealed class ChatLive(IServiceProvider services)
{
    public const string MessageType = "chat.message";
    public const string ReadType = "chat.read";
    public const string ConversationType = "chat.conversation";
    public const string ChangedType = "chat.message.changed";
    public const string InvitationType = "chat.invitation";

    public Task MessageAsync(Conversation chat, Message message, CancellationToken ct) =>
        SendAsync(chat.Members.Select(m => m.UserId), MessageType,
            new { conversationId = chat.Id, seq = message.Seq, senderId = message.SenderId, mentions = message.Mentions }, message.Seq, ct);

    public Task ChangedAsync(Conversation chat, Message message, CancellationToken ct) =>
        SendAsync(chat.Members.Select(m => m.UserId), ChangedType,
            new { conversationId = chat.Id, seq = message.Seq, senderId = message.SenderId }, null, ct);

    public const string CallType = "chat.call";

    /// <summary>Relays one call signal (offer, answer, candidate, hang-up...) to the other person of a direct chat. Never stored.</summary>
    public Task CallAsync(Conversation chat, string from, object signal) =>
        SendAsync(chat.Members.Select(m => m.UserId).Where(u => u != from), CallType, signal, null, CancellationToken.None);

    public const string GroupCallType = "chat.group-call";

    /// <summary>Tells the other members of a group or channel that <paramref name="from"/> started a call (T7). The call itself runs on the media server.</summary>
    public Task GroupCallAsync(Conversation chat, string from, object notice) =>
        SendAsync(chat.Members.Select(m => m.UserId).Where(u => u != from), GroupCallType, notice, null, CancellationToken.None);

    /// <summary>Rings colleagues who were added to the call of an external chat (T8). Same notice as a group call; the page joins them by the pair, not by a chat they are not in.</summary>
    public Task GuestRingAsync(IEnumerable<string> userIds, object notice) =>
        SendAsync(userIds, GroupCallType, notice, null, CancellationToken.None);

    public const string TypingType = "chat.typing";
    public const string PeerReadType = "chat.peer-read";

    /// <summary>Tells the other members of a (not external) chat that <paramref name="userId"/> is typing. Never stored.</summary>
    public Task TypingAsync(Conversation chat, string userId) =>
        chat.Kind == ConversationKind.External ? Task.CompletedTask
            : SendAsync(chat.Members.Select(m => m.UserId).Where(u => u != userId), TypingType, new { conversationId = chat.Id, userId }, null, CancellationToken.None);

    /// <summary>Tells the other members of a direct chat how far <paramref name="userId"/> has read (the "seen" mark).</summary>
    public Task PeerReadAsync(Conversation chat, string userId, long seq, CancellationToken ct) =>
        chat.Kind != ConversationKind.Direct ? Task.CompletedTask
            : SendAsync(chat.Members.Select(m => m.UserId).Where(u => u != userId), PeerReadType, new { conversationId = chat.Id, userId, seq }, null, ct);

    public const string ReportResolvedType = "chat.report-resolved";

    /// <summary>Tells the person who made a report that the moderators dealt with it (dismissed, or the message removed). Says nothing about the other person.</summary>
    public Task ReportResolvedAsync(string reporterId, int reportId, string status, CancellationToken ct) =>
        SendAsync([reporterId], ReportResolvedType, new { reportId, status }, null, ct);

    public Task InvitationAsync(string userId, CancellationToken ct) =>
        SendAsync([userId], InvitationType, new { }, null, ct);

    public const string CallGuestsType = "chat.call-guests";

    /// <summary>Tells one person that the list of colleagues in the call of an external chat (or the calls they may join) changed.</summary>
    public Task CallGuestsAsync(string userId, CancellationToken ct) =>
        SendAsync([userId], CallGuestsType, new { }, null, ct);

    public Task ReadAsync(Conversation chat, string userId, long seq, CancellationToken ct) =>
        SendAsync([userId], ReadType, new { conversationId = chat.Id, seq }, null, ct);

    public Task NewConversationAsync(Conversation chat, CancellationToken ct) =>
        SendAsync(chat.Members.Select(m => m.UserId), ConversationType, new { conversationId = chat.Id }, null, ct);

    private async Task SendAsync(IEnumerable<string> users, string type, object payload, long? seq, CancellationToken ct)
    {
        if (services.GetService<ILiveNotifier>() is not { } live) return;
        var body = JsonSerializer.SerializeToElement(payload, JsonSerializerOptions.Web);
        foreach (var user in users)
        {
            try { await live.PublishAsync(LiveTopics.User(user), type, body, seq, ct); }
            catch (Exception) when (!ct.IsCancellationRequested) { /* best effort: the message is saved, the client resyncs */ }
        }
    }
}
