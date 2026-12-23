using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.CallAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Calls;

/// <param name="Calls">Calls are on at all.</param>
/// <param name="GroupCalls">A media server is configured: groups and channels can call.</param>
public sealed record CallConfigDto(bool Calls, bool GroupCalls);

public sealed record GetCallConfigQuery : IQuery<Result<CallConfigDto>>;

public sealed class GetCallConfigHandler(IOptions<ChatOptions> options) : IQueryHandler<GetCallConfigQuery, Result<CallConfigDto>>
{
    public ValueTask<Result<CallConfigDto>> Handle(GetCallConfigQuery query, CancellationToken ct) =>
        ValueTask.FromResult(Result<CallConfigDto>.Success(new CallConfigDto(options.Value.CallsEnabled, options.Value.GroupCallsOn)));
}

/// <param name="Url">Where the browser connects (the media server).</param>
/// <param name="Token">What lets this person join this room only, for a few minutes.</param>
public sealed record RoomDto(string Url, string Token, string Room, int ExpiresInSeconds);

/// <summary>
/// Joins (or starts) the call of a group or channel: checks the person is a member and hands back a short-lived join token for
/// that room. <paramref name="Ring"/> says this person is starting the call: the other members get a notice with Join and Ignore.
/// Only the module knows who may join; the media server just trusts the token.
/// </summary>
public sealed record JoinRoomCommand(int ConversationId, string? Media, bool Ring) : ICommand<Result<RoomDto>>;

public sealed class JoinRoomHandler(IReadRepository<Conversation> chats, IReadRepository<CallRecord> calls, IAccessScopes access, ITenantContext tenant,
    ChatNames names, ChatLive live, IOptions<ChatOptions> options, TimeProvider clock, IReadRepository<ExternalPolicy>? policies = null,
    IReadRepository<ExternalBlock>? blocks = null, IExternalPeers? peers = null, IReadRepository<ExternalCallGuest>? guests = null, ITenantDirectory? directory = null) : ICommandHandler<JoinRoomCommand, Result<RoomDto>>
{
    public async ValueTask<Result<RoomDto>> Handle(JoinRoomCommand command, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.CallsEnabled) return Result<RoomDto>.Forbidden("Calls are switched off.");
        if (!o.GroupCallsOn) return Result<RoomDto>.Forbidden("Group calls need a media server.");
        if (access.UserId is not { Length: > 0 } me || tenant.TenantId is not { Length: > 0 } tenantId) return Result<RoomDto>.Unauthorized("Sign in first.");
        var media = command.Media ?? "audio";
        if (!CallSignals.Media.Contains(media)) return Result<RoomDto>.Invalid(new ValidationError("A call is audio or video."));
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat is null || !chat.HasMember(me)) return Result<RoomDto>.NotFound("Conversation not found.");
        if (chat.Kind == ConversationKind.External) return await JoinExternalAsync(chat, me, tenantId, media, command.Ring, o, ct);
        if (chat.Kind is not (ConversationKind.Group or ConversationKind.Channel)) return Result<RoomDto>.Invalid(new ValidationError("Group calls are for groups and channels."));

        var room = LiveKit.RoomName(tenantId, chat.Id);
        var who = (await names.ResolveAsync([me], ct)).GetValueOrDefault(me, me);
        var token = LiveKit.Token(o, room, me, who, chat.MemberOf(me)?.Role == MemberRole.Owner, clock.GetUtcNow());

        // Ring only when the call is not already running (the webhook keeps the record) and the group is small enough to ring.
        if (command.Ring && chat.Members.Count <= o.GroupCallRingLimit && await calls.FirstOrDefaultAsync(new OpenCallSpec(chat.Id), ct) is null)
            await live.GroupCallAsync(chat, me, new { conversationId = chat.Id, from = me, name = who, media, title = chat.Title });

        return Result<RoomDto>.Success(new RoomDto(o.SfuUrl!, token, room, o.SfuTokenMinutes * 60));
    }

    /// <summary>
    /// The room of an external chat (T8): both organisations must allow group calls, this person must not have blocked the other, and
    /// the tenant with the smaller id is the host that mints the tokens. The host's person gets theirs here; the other side asks the
    /// host through the module's single door between tenants, so only the host ever signs a token for the other side.
    /// </summary>
    private async Task<Result<RoomDto>> JoinExternalAsync(Conversation chat, string me, string mine, string media, bool ring, ChatOptions o, CancellationToken ct)
    {
        const string off = "Group calls with other organisations are switched off for your organisation, or for that one.";
        if (policies is null || blocks is null || peers is null || chat.PeerTenantId is not { Length: > 0 } other || chat.PeerUserId is not { Length: > 0 } peerUser)
            return Result<RoomDto>.NotFound("Conversation not found.");
        if (!ExternalPolicy.AllowsGroupCalls(await policies.FirstOrDefaultAsync(new PolicySpec(), ct), other)) return Result<RoomDto>.Forbidden(off);
        if (await blocks.FirstOrDefaultAsync(new BlockedSpec(me, other, peerUser), ct) is not null) return Result<RoomDto>.Forbidden(off);

        var pairId = chat.Key[2..];
        var who = (await names.ResolveAsync([me], ct)).GetValueOrDefault(me, me);
        if (LiveKit.HostTenant(mine, other) == mine)
        {
            var room = LiveKit.PairRoomName(mine, pairId);
            var token = LiveKit.Token(o, room, LiveKit.GuestIdentity(mine, me), who, admin: true, clock.GetUtcNow(), LiveKit.OrganisationOf(directory, mine));
            if (ring) { await RingAsync(other, pairId, mine, me, who, media, ct); await RingColleaguesAsync(guests, blocks, live, chat, pairId, who, media, ct); }
            return Result<RoomDto>.Success(new RoomDto(o.SfuUrl!, token, room, o.SfuTokenMinutes * 60));
        }
        var answer = await peers.SendAsync(other, new RequestExternalRoomTokenCommand(pairId, mine, me, who, media), ct);
        if (!answer.IsSuccess) return Result<RoomDto>.Forbidden("The other organisation could not take the call.");
        if (ring) { await RingAsync(other, pairId, mine, me, who, media, ct); await RingColleaguesAsync(guests, blocks, live, chat, pairId, who, media, ct); }
        return Result<RoomDto>.Success(answer.Value);
    }

    /// <summary>
    /// Rings the colleagues of this organisation that the other side accepted for the call of this pair. Best effort, and only live
    /// notices: nothing is stored. Used by the starter's side and, when the other organisation rings, by the receiving side.
    /// </summary>
    internal static async Task RingColleaguesAsync(IReadRepository<ExternalCallGuest>? guests, IReadRepository<ExternalBlock>? blocks, ChatLive live, Conversation chat, string pairId, string who, string media, CancellationToken ct)
    {
        if (guests is null) return;
        try
        {
            var own = (await guests.ListAsync(new CallGuestsOfPairSpec(pairId), ct))
                .Where(g => g.Direction == GuestDirection.Outgoing && g.Status == GuestStatus.Accepted).Select(g => g.UserId).Distinct(StringComparer.Ordinal).ToList();
            // A colleague who blocked the other organisation's person is not rung.
            if (blocks is not null && chat.PeerTenantId is { Length: > 0 } t && chat.PeerUserId is { Length: > 0 } u)
                foreach (var colleague in own.ToList())
                    if (await blocks.FirstOrDefaultAsync(new BlockedSpec(colleague, t, u), ct) is not null) own.Remove(colleague);
            if (own.Count > 0) await live.GuestRingAsync(own, new { conversationId = 0, from = "", name = who, media, title = chat.Title, pairId });
        }
        catch (Exception) when (!ct.IsCancellationRequested) { /* the colleagues still see the call in their list */ }
    }

    /// <summary>Tells the other organisation's person that a call began. Best effort: the call itself does not depend on it.</summary>
    private async Task RingAsync(string other, string pairId, string mine, string me, string who, string media, CancellationToken ct)
    {
        try { await peers!.SendAsync(other, new ReceiveExternalGroupRingCommand(pairId, mine, me, who, media), ct); }
        catch (Exception) when (!ct.IsCancellationRequested) { /* nobody is rung; the person who started is still in the room */ }
    }
}

/// <summary>
/// A person of the other organisation asks the host for a join token of the room of their external chat (internal: only the
/// module's own door runs it, no endpoint takes it from a client). The host checks its own side again: the chat's recorded peer,
/// its policy, its block list. A guest never gets the right to mute or remove people.
/// </summary>
public sealed record RequestExternalRoomTokenCommand(string PairId, string FromTenant, string FromUser, string DisplayName, string Media) : ICommand<Result<RoomDto>>;

public sealed class RequestExternalRoomTokenHandler(IReadRepository<Conversation> chats, IReadRepository<ExternalPolicy> policies, IReadRepository<ExternalBlock> blocks,
    ITenantContext tenant, IOptions<ChatOptions> options, TimeProvider clock, IReadRepository<ExternalCallGuest>? guests = null, ITenantDirectory? directory = null)
    : ICommandHandler<RequestExternalRoomTokenCommand, Result<RoomDto>>
{
    public async ValueTask<Result<RoomDto>> Handle(RequestExternalRoomTokenCommand command, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.CallsEnabled || !o.GroupCallsOn) return Result<RoomDto>.Forbidden();
        if (tenant.TenantId is not { Length: > 0 } mine || LiveKit.HostTenant(mine, command.FromTenant) != mine) return Result<RoomDto>.Forbidden();
        if (!CallSignals.Media.Contains(command.Media)) return Result<RoomDto>.Invalid(new ValidationError("A call is audio or video."));
        var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(command.PairId)), ct);
        if (chat is null || chat.Kind != ConversationKind.External || chat.PeerTenantId != command.FromTenant) return Result<RoomDto>.NotFound();
        // The pair's other person, or a colleague of theirs that our pair member accepted.
        if (chat.PeerUserId != command.FromUser
            && (guests is null || await guests.FirstOrDefaultAsync(new AcceptedOtherGuestSpec(command.PairId, command.FromUser), ct) is null))
            return Result<RoomDto>.NotFound();
        if (!ExternalPolicy.AllowsGroupCalls(await policies.FirstOrDefaultAsync(new PolicySpec(), ct), command.FromTenant)) return Result<RoomDto>.Forbidden();
        var local = chat.Members.FirstOrDefault()?.UserId;
        if (local is null || await blocks.FirstOrDefaultAsync(new BlockedSpec(local, command.FromTenant, command.FromUser), ct) is not null) return Result<RoomDto>.Forbidden();

        var name = command.DisplayName.Trim();
        if (name.Length == 0) name = command.FromUser;
        if (name.Length > 100) name = name[..100];
        var room = LiveKit.PairRoomName(mine, command.PairId);
        var token = LiveKit.Token(o, room, LiveKit.GuestIdentity(command.FromTenant, command.FromUser), name, admin: false, clock.GetUtcNow(), LiveKit.OrganisationOf(directory, command.FromTenant));
        return Result<RoomDto>.Success(new RoomDto(o.SfuUrl!, token, room, o.SfuTokenMinutes * 60));
    }
}

/// <summary>What the media server's webhook told us (internal: the endpoint checks the signature first, then runs this in the room's tenant).</summary>
/// <param name="Event">room_started, participant_joined, participant_left or room_finished.</param>
public sealed record RecordCallEventCommand(string Event, int ConversationId, string? UserId, int InRoom, DateTimeOffset At) : ICommand<Result>;

public sealed class RecordCallEventHandler(IRepository<CallRecord> calls, IReadRepository<Conversation> chats) : ICommandHandler<RecordCallEventCommand, Result>
{
    public async ValueTask<Result> Handle(RecordCallEventCommand command, CancellationToken ct)
    {
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat is null || chat.Kind is not (ConversationKind.Group or ConversationKind.Channel)) return Result.NotFound();
        var open = await calls.FirstOrDefaultAsync(new OpenCallSpec(chat.Id), ct);
        switch (command.Event)
        {
            case "room_started":
                if (open is null) await calls.AddAsync(new CallRecord(chat.Id, command.At), ct);
                break;
            case "participant_joined" when command.UserId is { Length: > 0 } user:
                if (open is null) { open = new CallRecord(chat.Id, command.At); await calls.AddAsync(open, ct); }
                open.Joined(user, command.InRoom);
                await calls.UpdateAsync(open, ct);
                break;
            case "participant_left" when open is not null:
                open.Left();
                await calls.UpdateAsync(open, ct);
                break;
            case "room_finished" when open is not null:
                open.Ended(command.At);
                await calls.UpdateAsync(open, ct);
                break;
        }
        return Result.Success();
    }
}

public sealed record CallDto(int Id, string? StartedBy, string? StartedByName, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, int Peak);

public sealed record ListCallsQuery(int ConversationId) : IQuery<Result<IReadOnlyList<CallDto>>>;

/// <summary>The latest group calls of a chat, for its members.</summary>
public sealed class ListCallsHandler(IReadRepository<Conversation> chats, IReadRepository<CallRecord> calls, IAccessScopes access, ChatNames names,
    IReadRepository<PairCallRecord>? pairCalls = null) : IQueryHandler<ListCallsQuery, Result<IReadOnlyList<CallDto>>>
{
    public async ValueTask<Result<IReadOnlyList<CallDto>>> Handle(ListCallsQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IReadOnlyList<CallDto>>.Unauthorized("Sign in first.");
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(query.ConversationId), ct);
        if (chat is null || !chat.HasMember(me)) return Result<IReadOnlyList<CallDto>>.NotFound("Conversation not found.");
        if (chat.Kind == ConversationKind.External)
        {
            // An external chat keeps its calls per pair, in both organisations; the person's name came with the call.
            if (pairCalls is null) return Result<IReadOnlyList<CallDto>>.Success([]);
            var pair = await pairCalls.ListAsync(new PairCallsOfSpec(chat.Key[2..], 20), ct);
            return Result<IReadOnlyList<CallDto>>.Success([.. pair.Select(c => new CallDto(c.Id, c.StartedBy, c.StartedByName, c.StartedAt, c.EndedAt, c.Peak))]);
        }
        var list = await calls.ListAsync(new CallsOfSpec(chat.Id, 20), ct);
        var who = await names.ResolveAsync(list.Where(c => c.StartedBy is not null).Select(c => c.StartedBy!), ct);
        return Result<IReadOnlyList<CallDto>>.Success([.. list.Select(c => new CallDto(c.Id, c.StartedBy, c.StartedBy is null ? null : who.GetValueOrDefault(c.StartedBy, c.StartedBy), c.StartedAt, c.EndedAt, c.Peak))]);
    }
}

/// <summary>Keeps one ring from following another too fast for the same pair, so a person cannot make the other side's phone ring all day (per process).</summary>
public sealed class ExternalRingThrottle(TimeProvider clock)
{
    public static readonly TimeSpan Gap = TimeSpan.FromSeconds(30);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _last = new();

    /// <summary>True when a ring for this pair may go out now (and notes it).</summary>
    public bool Allow(string tenantId, string pairId)
    {
        var now = clock.GetUtcNow();
        var key = tenantId + "|" + pairId;
        var allowed = false;
        _last.AddOrUpdate(key, _ => { allowed = true; return now; }, (_, last) => { allowed = now - last >= Gap; return allowed ? now : last; });
        if (_last.Count > 5000) foreach (var old in _last.Where(e => now - e.Value > Gap).Select(e => e.Key).ToList()) _last.TryRemove(old, out _);
        return allowed;
    }
}

/// <summary>
/// The other organisation's person started the call of your shared chat (internal: only the module's own door runs it). Checked like
/// an incoming message: the chat's recorded peer, your policy and block list. It rings the local person only, over the live hub;
/// nothing is stored. The notice is the same one a group call sends, so the page shows the usual Join banner.
/// </summary>
public sealed record ReceiveExternalGroupRingCommand(string PairId, string FromTenant, string FromUser, string DisplayName, string Media) : ICommand<Result>;

public sealed class ReceiveExternalGroupRingHandler(IReadRepository<Conversation> chats, IReadRepository<ExternalPolicy> policies, IReadRepository<ExternalBlock> blocks,
    ChatLive live, IOptions<ChatOptions> options, ITenantContext tenant, ExternalRingThrottle? throttle = null, IReadRepository<ExternalCallGuest>? guests = null)
    : ICommandHandler<ReceiveExternalGroupRingCommand, Result>
{
    public async ValueTask<Result> Handle(ReceiveExternalGroupRingCommand command, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.CallsEnabled || !o.GroupCallsOn) return Result.Forbidden();
        if (!CallSignals.Media.Contains(command.Media)) return Result.Invalid(new ValidationError("A call is audio or video."));
        var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(command.PairId)), ct);
        if (chat is null || chat.Kind != ConversationKind.External || chat.PeerTenantId != command.FromTenant || chat.PeerUserId != command.FromUser) return Result.NotFound();
        if (!ExternalPolicy.AllowsGroupCalls(await policies.FirstOrDefaultAsync(new PolicySpec(), ct), command.FromTenant)) return Result.Forbidden();
        var local = chat.Members.FirstOrDefault()?.UserId;
        if (local is null || await blocks.FirstOrDefaultAsync(new BlockedSpec(local, command.FromTenant, command.FromUser), ct) is not null) return Result.Forbidden();
        if (throttle is not null && tenant.TenantId is { Length: > 0 } mine && !throttle.Allow(mine, command.PairId)) return Result.Conflict("Rung a moment ago.");

        var name = command.DisplayName.Trim();
        if (name.Length == 0) name = chat.Title;
        if (name.Length > 100) name = name[..100];
        await live.GroupCallAsync(chat, command.FromUser, new { conversationId = chat.Id, from = command.FromUser, name, media = command.Media, title = chat.Title });
        await JoinRoomHandler.RingColleaguesAsync(guests, blocks, live, chat, command.PairId, name, command.Media, ct);
        return Result.Success();
    }
}
