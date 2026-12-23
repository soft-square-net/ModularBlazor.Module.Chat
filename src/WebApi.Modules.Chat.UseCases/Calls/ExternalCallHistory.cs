using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.CallAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Calls;

/// <summary>
/// What the media server's webhook told the HOST organisation about the room of an external chat (internal: the endpoint checks the
/// signature, reads the host from the room name and runs this in that tenant). When the room ends, the host hands the finished record
/// to the other organisation, so both keep the history of the call. Best effort: if the other organisation cannot be reached, only the
/// host has the record.
/// </summary>
/// <param name="Event">room_started, participant_joined, participant_left or room_finished.</param>
/// <param name="Identity">The media-server identity (<c>tenant:user</c>) of the participant, for joins and leaves.</param>
public sealed record RecordPairCallEventCommand(string Event, string PairId, string? Identity, string? Name, int InRoom, DateTimeOffset At) : ICommand<Result>;

public sealed class RecordPairCallEventHandler(IReadRepository<Conversation> chats, IRepository<PairCallRecord> calls, ITenantContext tenant, IExternalPeers? peers = null)
    : ICommandHandler<RecordPairCallEventCommand, Result>
{
    public async ValueTask<Result> Handle(RecordPairCallEventCommand command, CancellationToken ct)
    {
        var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(command.PairId)), ct);
        // Only the host keeps the room's own record: the webhook of a room is the host's business.
        if (chat is not { Kind: ConversationKind.External } || chat.PeerTenantId is not { Length: > 0 } other
            || tenant.TenantId is not { Length: > 0 } mine || LiveKit.HostTenant(mine, other) != mine) return Result.NotFound();

        var open = await calls.FirstOrDefaultAsync(new OpenPairCallSpec(command.PairId), ct);
        switch (command.Event)
        {
            case "room_started":
                if (open is null) await calls.AddAsync(new PairCallRecord(command.PairId, hosted: true, command.At), ct);
                break;
            case "participant_joined" when command.Identity is { Length: > 0 } identity:
                if (open is null) { open = new PairCallRecord(command.PairId, hosted: true, command.At); await calls.AddAsync(open, ct); }
                open.Joined(identity, command.Name, command.InRoom);
                await calls.UpdateAsync(open, ct);
                break;
            case "participant_left" when open is not null:
                open.Left();
                await calls.UpdateAsync(open, ct);
                break;
            case "room_finished" when open is not null:
                open.Ended(command.At);
                await calls.UpdateAsync(open, ct);
                await PairCallHandover.TryAsync(peers, calls, mine, open, other, ct);
                break;
        }
        return Result.Success();
    }

}

/// <summary>
/// Hands a finished call to the other organisation. Done when the room ends, and again by the outbox job while the other organisation
/// cannot be reached ("unavailable"). Any other answer is final (they have it, or will never take it), so the record stops waiting.
/// </summary>
internal static class PairCallHandover
{
    /// <summary>After this long a call that could not be handed over is given up on.</summary>
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(7);

    public static async Task<bool> TryAsync(IExternalPeers? peers, IRepository<PairCallRecord> calls, string mine, PairCallRecord record, string other, CancellationToken ct)
    {
        if (peers is null) return false;
        Result<Result> answer;
        try { answer = await peers.SendAsync(other, new ReceiveExternalCallRecordCommand(record.PairId, mine, record.StartedBy, record.StartedByName, record.StartedAt, record.EndedAt, record.Peak), ct); }
        catch (Exception) when (!ct.IsCancellationRequested) { return false; }
        if (answer.Status == ResultStatus.Unavailable) return false;
        record.HandedOver();
        await calls.UpdateAsync(record, ct);
        return true;
    }
}

/// <summary>
/// The outbox job's second errand: sends finished calls the other organisation did not get yet (it was down at the end of the call).
/// Gives up on a call after a week. Returns how many were delivered. Safe to repeat: the other side keeps a call once.
/// </summary>
public sealed record RetryPairCallHandoversCommand(int Batch = 20) : ICommand<Result<int>>;

public sealed class RetryPairCallHandoversHandler(IRepository<PairCallRecord> calls, IReadRepository<Conversation> chats, ITenantContext tenant, TimeProvider clock, IExternalPeers? peers = null)
    : ICommandHandler<RetryPairCallHandoversCommand, Result<int>>
{
    public async ValueTask<Result<int>> Handle(RetryPairCallHandoversCommand command, CancellationToken ct)
    {
        if (peers is null || tenant.TenantId is not { Length: > 0 } mine) return Result<int>.Success(0);
        var delivered = 0;
        foreach (var record in await calls.ListAsync(new PendingHandoverSpec(Math.Clamp(command.Batch, 1, 100)), ct))
        {
            var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(record.PairId)), ct);
            var tooOld = clock.GetUtcNow() - (record.EndedAt ?? record.StartedAt) > PairCallHandover.GiveUpAfter;
            if (chat?.PeerTenantId is not { Length: > 0 } other || tooOld) { record.HandedOver(); await calls.UpdateAsync(record, ct); continue; }
            if (await PairCallHandover.TryAsync(peers, calls, mine, record, other, ct)) delivered++;
        }
        return Result<int>.Success(delivered);
    }
}

/// <summary>
/// The host organisation hands over a finished call of your shared chat (internal: only the module's own door runs it). Only the host of
/// the pair may report, and only for a chat whose recorded peer is that host. A call reported twice is kept once.
/// </summary>
public sealed record ReceiveExternalCallRecordCommand(string PairId, string FromTenant, string? StartedBy, string? StartedByName, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, int Peak)
    : ICommand<Result>;

public sealed class ReceiveExternalCallRecordHandler(IReadRepository<Conversation> chats, IRepository<PairCallRecord> calls, ITenantContext tenant) : ICommandHandler<ReceiveExternalCallRecordCommand, Result>
{
    public async ValueTask<Result> Handle(ReceiveExternalCallRecordCommand command, CancellationToken ct)
    {
        var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(command.PairId)), ct);
        if (chat is not { Kind: ConversationKind.External } || chat.PeerTenantId != command.FromTenant
            || tenant.TenantId is not { Length: > 0 } mine || LiveKit.HostTenant(mine, command.FromTenant) != command.FromTenant) return Result.NotFound();
        if (command.EndedAt is null) return Result.Invalid(new ValidationError("A call is handed over when it has ended."));

        var known = await calls.ListAsync(new PairCallsOfSpec(command.PairId, 50), ct);
        if (known.Any(k => k.StartedAt == command.StartedAt)) return Result.Success();
        await calls.AddAsync(PairCallRecord.Copy(command.PairId, command.StartedBy, command.StartedByName, command.StartedAt, command.EndedAt, command.Peak), ct);
        return Result.Success();
    }
}
