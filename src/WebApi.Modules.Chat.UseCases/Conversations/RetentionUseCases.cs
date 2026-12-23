using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.UseCases.Moderation;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

/// <summary>
/// Retention: removes the text, mentions and file links of messages older than <c>Chat:RetentionDays</c> (a tombstone
/// stays, so message numbers and unread counts keep working). Does nothing while the setting is 0. Works in batches;
/// answers how many it removed, so the caller runs it again while the answer equals the batch size.
/// </summary>
public sealed record PurgeOldMessagesCommand(int Batch = 500) : ICommand<Result<int>>;

public sealed class PurgeOldMessagesHandler(IRepository<Message> messages, IOptions<ChatOptions> options, TimeProvider clock, HoldGuard? holds = null)
    : ICommandHandler<PurgeOldMessagesCommand, Result<int>>
{
    public async ValueTask<Result<int>> Handle(PurgeOldMessagesCommand command, CancellationToken ct)
    {
        var days = options.Value.RetentionDays;
        if (days <= 0) return 0;
        var now = clock.GetUtcNow();
        var (heldChats, heldUsers) = holds is null ? ([], []) : await holds.ActiveAsync(ct); // a hold freezes retention
        var old = await messages.ListAsync(new MessagesToPurgeSpec(now.AddDays(-days), Math.Clamp(command.Batch, 1, 2000), heldChats, heldUsers), ct);
        foreach (var message in old) message.Purge(now);
        if (old.Count > 0) await messages.UpdateRangeAsync(old, ct);
        return old.Count;
    }
}
