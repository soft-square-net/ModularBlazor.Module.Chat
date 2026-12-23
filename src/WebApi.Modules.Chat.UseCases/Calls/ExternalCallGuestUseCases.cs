using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;
using soft.square.net.WebApi.Modules.Chat.UseCases.Moderation;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Calls;

// ---- Colleagues in the group call of an external chat (T8) ----------------------------------------------------------
// The pair member of one organisation proposes colleagues of their own; the pair member of the other organisation agrees or not.
// Nobody is shown to an organisation without a person of that organisation agreeing. Only module-to-module commands cross
// the door; no endpoint takes them from a client.

/// <summary>A colleague as one organisation names them to the other.</summary>
public sealed record CallGuestRef(string UserId, string Name);

/// <param name="Direction">outgoing (a colleague of ours) or incoming (a colleague of the other organisation).</param>
/// <param name="Status">pending, accepted or declined.</param>
public sealed record CallGuestDto(int Id, string Direction, string Name, string Status)
{
    public static CallGuestDto Of(ExternalCallGuest g) => new(g.Id, g.Direction == GuestDirection.Outgoing ? "outgoing" : "incoming", g.Name, g.Status.ToString().ToLowerInvariant());
}

/// <summary>A call this person was added to and may join.</summary>
public sealed record CallInvitationDto(string PairId, string With);

internal static class ExternalCallGuests
{
    public const string Off = "Group calls with other organisations are switched off for your organisation, or for that one.";

    /// <summary>The pair chat of this person: external, theirs, with a recorded peer.</summary>
    public static async Task<Conversation?> MyPairChatAsync(IReadRepository<Conversation> chats, int conversationId, string me, CancellationToken ct)
    {
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(conversationId), ct);
        return chat is { Kind: ConversationKind.External } && chat.HasMember(me) && chat.PeerTenantId is { Length: > 0 } && chat.PeerUserId is { Length: > 0 } ? chat : null;
    }

    /// <summary>The pair chat a message from the other organisation belongs to (their tenant and person must match what we recorded).</summary>
    public static async Task<Conversation?> PairChatFromAsync(IReadRepository<Conversation> chats, string pairId, string fromTenant, string fromUser, CancellationToken ct)
    {
        var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(pairId)), ct);
        return chat is { Kind: ConversationKind.External } && chat.PeerTenantId == fromTenant && chat.PeerUserId == fromUser ? chat : null;
    }
}

/// <summary>
/// The pair member proposes colleagues of their own organisation for the call of an external chat. The other organisation's pair
/// member is asked; a colleague can join only after that person accepts. At most 5 at a time and 10 per chat.
/// </summary>
public sealed record AddCallGuestsCommand(int ConversationId, IReadOnlyList<string> UserIds) : ICommand<Result<IReadOnlyList<CallGuestDto>>>;

public sealed class AddCallGuestsHandler(IReadRepository<Conversation> chats, IRepository<ExternalCallGuest> guests, IReadRepository<ExternalPolicy> policies,
    IReadRepository<ExternalBlock> blocks, IExternalPeers peers, ITenantContext tenant, IAccessScopes access, ChatNames names, TimeProvider clock, AuditWriter? audit = null)
    : ICommandHandler<AddCallGuestsCommand, Result<IReadOnlyList<CallGuestDto>>>
{
    public async ValueTask<Result<IReadOnlyList<CallGuestDto>>> Handle(AddCallGuestsCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me || tenant.TenantId is not { Length: > 0 } mine) return Result<IReadOnlyList<CallGuestDto>>.Unauthorized("Sign in first.");
        var chat = await ExternalCallGuests.MyPairChatAsync(chats, command.ConversationId, me, ct);
        if (chat is null) return Result<IReadOnlyList<CallGuestDto>>.NotFound("Conversation not found.");
        var other = chat.PeerTenantId!;
        if (!ExternalPolicy.AllowsGroupCalls(await policies.FirstOrDefaultAsync(new PolicySpec(), ct), other)
            || await blocks.FirstOrDefaultAsync(new BlockedSpec(me, other, chat.PeerUserId!), ct) is not null)
            return Result<IReadOnlyList<CallGuestDto>>.Forbidden(ExternalCallGuests.Off);

        var pairId = chat.Key[2..];
        var existing = await guests.ListAsync(new CallGuestsOfPairSpec(pairId), ct);
        var taken = existing.Where(g => g.Direction == GuestDirection.Outgoing && g.Status is GuestStatus.Pending or GuestStatus.Accepted).Select(g => g.UserId).ToHashSet(StringComparer.Ordinal);

        var wanted = command.UserIds.Where(u => !string.IsNullOrWhiteSpace(u) && u != me && !taken.Contains(u)).Distinct(StringComparer.Ordinal).ToList();
        if (wanted.Count == 0) return Result<IReadOnlyList<CallGuestDto>>.Invalid(new ValidationError("UserIds", "Choose at least one colleague who is not in the call yet."));
        if (wanted.Count > ExternalCallGuest.PerRequest) return Result<IReadOnlyList<CallGuestDto>>.Invalid(new ValidationError("UserIds", $"At most {ExternalCallGuest.PerRequest} at a time."));
        if (taken.Count + wanted.Count > ExternalCallGuest.PerPair) return Result<IReadOnlyList<CallGuestDto>>.Conflict($"At most {ExternalCallGuest.PerPair} colleagues can be added to one call.");

        var resolved = await names.ResolveAsync(wanted, ct);
        var known = wanted.Where(resolved.ContainsKey).ToList();
        if (known.Count != wanted.Count) return Result<IReadOnlyList<CallGuestDto>>.Invalid(new ValidationError("UserIds", "Someone you chose could not be found in your organisation."));

        var refs = known.Select(u => new CallGuestRef(u, resolved[u])).ToList();
        var asked = await peers.SendAsync(other, new ProposeCallGuestsCommand(pairId, mine, me, refs), ct);
        if (!asked.IsSuccess) return Result<IReadOnlyList<CallGuestDto>>.Forbidden("The other organisation could not take the request.");

        var now = clock.GetUtcNow();
        foreach (var r in refs)
        {
            await guests.AddAsync(new ExternalCallGuest(pairId, GuestDirection.Outgoing, r.UserId, r.Name, now), ct);
            if (audit is not null) await audit.WriteAsync("callguest.propose", $"chat:{chat.Id} pair:{pairId} colleague:{r.UserId}", null, ct);
        }
        return Result<IReadOnlyList<CallGuestDto>>.Success([.. (await guests.ListAsync(new CallGuestsOfPairSpec(pairId), ct)).Select(CallGuestDto.Of)]);
    }
}

/// <summary>Run in the other organisation (internal): records the proposal for its pair member to answer. Checked like an incoming message.</summary>
public sealed record ProposeCallGuestsCommand(string PairId, string FromTenant, string FromUser, IReadOnlyList<CallGuestRef> Guests) : ICommand<Result>;

public sealed class ProposeCallGuestsHandler(IReadRepository<Conversation> chats, IRepository<ExternalCallGuest> guests, IReadRepository<ExternalPolicy> policies,
    IReadRepository<ExternalBlock> blocks, ChatLive live, TimeProvider clock) : ICommandHandler<ProposeCallGuestsCommand, Result>
{
    public async ValueTask<Result> Handle(ProposeCallGuestsCommand command, CancellationToken ct)
    {
        var chat = await ExternalCallGuests.PairChatFromAsync(chats, command.PairId, command.FromTenant, command.FromUser, ct);
        if (chat is null) return Result.NotFound();
        if (!ExternalPolicy.AllowsGroupCalls(await policies.FirstOrDefaultAsync(new PolicySpec(), ct), command.FromTenant)) return Result.Forbidden();
        var local = chat.Members.FirstOrDefault()?.UserId;
        if (local is null || await blocks.FirstOrDefaultAsync(new BlockedSpec(local, command.FromTenant, command.FromUser), ct) is not null) return Result.Forbidden();
        if (command.Guests.Count is 0 or > ExternalCallGuest.PerRequest) return Result.Invalid(new ValidationError("Guests", "Between 1 and 5 colleagues at a time."));

        var existing = await guests.ListAsync(new CallGuestsOfPairSpec(command.PairId), ct);
        var live_ = existing.Where(g => g.Direction == GuestDirection.Incoming && g.Status is GuestStatus.Pending or GuestStatus.Accepted).Select(g => g.UserId).ToHashSet(StringComparer.Ordinal);
        var fresh = command.Guests.Where(g => !string.IsNullOrWhiteSpace(g.UserId) && g.UserId.Length <= ExternalCallGuest.UserIdMaxLength && !live_.Contains(g.UserId))
            .DistinctBy(g => g.UserId, StringComparer.Ordinal).ToList();
        if (live_.Count + fresh.Count > ExternalCallGuest.PerPair) return Result.Conflict("Too many colleagues for one call.");

        var now = clock.GetUtcNow();
        foreach (var g in fresh) await guests.AddAsync(new ExternalCallGuest(command.PairId, GuestDirection.Incoming, g.UserId, g.Name, now), ct);
        if (fresh.Count > 0) await live.CallGuestsAsync(local, ct);
        return Result.Success();
    }
}

/// <summary>The people added to (or proposed for) the call of an external chat, for either pair member.</summary>
public sealed record ListCallGuestsQuery(int ConversationId) : ICommand<Result<IReadOnlyList<CallGuestDto>>>;

public sealed class ListCallGuestsHandler(IReadRepository<Conversation> chats, IReadRepository<ExternalCallGuest> guests, IAccessScopes access)
    : ICommandHandler<ListCallGuestsQuery, Result<IReadOnlyList<CallGuestDto>>>
{
    public async ValueTask<Result<IReadOnlyList<CallGuestDto>>> Handle(ListCallGuestsQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IReadOnlyList<CallGuestDto>>.Unauthorized("Sign in first.");
        var chat = await ExternalCallGuests.MyPairChatAsync(chats, query.ConversationId, me, ct);
        if (chat is null) return Result<IReadOnlyList<CallGuestDto>>.NotFound("Conversation not found.");
        return Result<IReadOnlyList<CallGuestDto>>.Success([.. (await guests.ListAsync(new CallGuestsOfPairSpec(chat.Key[2..]), ct)).Select(CallGuestDto.Of)]);
    }
}

/// <summary>The pair member accepts or declines a colleague the other organisation proposed. The other side is told the answer.</summary>
public sealed record AnswerCallGuestCommand(int GuestId, bool Accept) : ICommand<Result<CallGuestDto>>;

public sealed class AnswerCallGuestHandler(IReadRepository<Conversation> chats, IRepository<ExternalCallGuest> guests, IExternalPeers peers, ITenantContext tenant,
    IAccessScopes access, TimeProvider clock, AuditWriter? audit = null) : ICommandHandler<AnswerCallGuestCommand, Result<CallGuestDto>>
{
    public async ValueTask<Result<CallGuestDto>> Handle(AnswerCallGuestCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me || tenant.TenantId is not { Length: > 0 } mine) return Result<CallGuestDto>.Unauthorized("Sign in first.");
        var row = await guests.FirstOrDefaultAsync(new CallGuestByIdSpec(command.GuestId), ct);
        if (row is null || row.Direction != GuestDirection.Incoming) return Result<CallGuestDto>.NotFound();
        var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(row.PairId)), ct);
        if (chat is not { Kind: ConversationKind.External } || !chat.HasMember(me) || chat.PeerTenantId is not { Length: > 0 } other) return Result<CallGuestDto>.NotFound();
        if (row.Status != GuestStatus.Pending) return Result<CallGuestDto>.Conflict("This request has been answered already.");

        var told = await peers.SendAsync(other, new ReceiveCallGuestAnswerCommand(row.PairId, mine, me, row.UserId, command.Accept), ct);
        if (!told.IsSuccess) return Result<CallGuestDto>.Forbidden("The other organisation could not be reached. Try again later.");
        row.Answer(command.Accept, clock.GetUtcNow());
        await guests.UpdateAsync(row, ct);
        if (audit is not null) await audit.WriteAsync(command.Accept ? "callguest.accept" : "callguest.decline", $"chat:{chat.Id} pair:{row.PairId} colleague:{row.UserId}", null, ct);
        return CallGuestDto.Of(row);
    }
}

/// <summary>Run in the proposing organisation (internal): the other pair member answered about one of our colleagues.</summary>
public sealed record ReceiveCallGuestAnswerCommand(string PairId, string FromTenant, string FromUser, string GuestUserId, bool Accepted) : ICommand<Result>;

public sealed class ReceiveCallGuestAnswerHandler(IReadRepository<Conversation> chats, IRepository<ExternalCallGuest> guests, ChatLive live, TimeProvider clock)
    : ICommandHandler<ReceiveCallGuestAnswerCommand, Result>
{
    public async ValueTask<Result> Handle(ReceiveCallGuestAnswerCommand command, CancellationToken ct)
    {
        var chat = await ExternalCallGuests.PairChatFromAsync(chats, command.PairId, command.FromTenant, command.FromUser, ct);
        if (chat is null) return Result.NotFound();
        var row = (await guests.ListAsync(new CallGuestsOfPairSpec(command.PairId), ct))
            .FirstOrDefault(g => g.Direction == GuestDirection.Outgoing && g.UserId == command.GuestUserId && g.Status == GuestStatus.Pending);
        if (row is null) return Result.NotFound();
        row.Answered(command.Accepted, clock.GetUtcNow());
        await guests.UpdateAsync(row, ct);
        if (chat.Members.FirstOrDefault()?.UserId is { } local) await live.CallGuestsAsync(local, ct);
        if (command.Accepted) await live.CallGuestsAsync(row.UserId, ct);
        return Result.Success();
    }
}

/// <summary>
/// Either pair member takes a colleague out of the call, or withdraws a proposal that is still waiting. The other organisation is told
/// first; then the row is closed here. The colleague can no longer join. Someone already in the room stays until their token lapses
/// (the host's pair member can remove them from the room with the usual room controls).
/// </summary>
public sealed record RemoveCallGuestCommand(int GuestId) : ICommand<Result<CallGuestDto>>;

public sealed class RemoveCallGuestHandler(IReadRepository<Conversation> chats, IRepository<ExternalCallGuest> guests, IExternalPeers peers, ITenantContext tenant,
    IAccessScopes access, ChatLive live, TimeProvider clock, AuditWriter? audit = null) : ICommandHandler<RemoveCallGuestCommand, Result<CallGuestDto>>
{
    public async ValueTask<Result<CallGuestDto>> Handle(RemoveCallGuestCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me || tenant.TenantId is not { Length: > 0 } mine) return Result<CallGuestDto>.Unauthorized("Sign in first.");
        var row = await guests.FirstOrDefaultAsync(new CallGuestByIdSpec(command.GuestId), ct);
        if (row is null) return Result<CallGuestDto>.NotFound();
        var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(row.PairId)), ct);
        if (chat is not { Kind: ConversationKind.External } || !chat.HasMember(me) || chat.PeerTenantId is not { Length: > 0 } other) return Result<CallGuestDto>.NotFound();
        if (row.Status is not (GuestStatus.Pending or GuestStatus.Accepted)) return Result<CallGuestDto>.Conflict("This colleague is not in the call.");

        var told = await peers.SendAsync(other, new ReceiveCallGuestRemovedCommand(row.PairId, mine, me, row.UserId, row.Direction == GuestDirection.Outgoing), ct);
        if (!told.IsSuccess) return Result<CallGuestDto>.Forbidden("The other organisation could not be reached. Try again later.");
        row.Remove(clock.GetUtcNow());
        await guests.UpdateAsync(row, ct);
        if (audit is not null) await audit.WriteAsync("callguest.remove", $"chat:{chat.Id} pair:{row.PairId} colleague:{row.UserId}", null, ct);
        if (row.Direction == GuestDirection.Outgoing) await live.CallGuestsAsync(row.UserId, ct);
        return CallGuestDto.Of(row);
    }
}

/// <summary>Run in the other organisation (internal): its pair member removed a colleague. <paramref name="TheirColleague"/> is true when the colleague was theirs, false when it was one of ours.</summary>
public sealed record ReceiveCallGuestRemovedCommand(string PairId, string FromTenant, string FromUser, string GuestUserId, bool TheirColleague) : ICommand<Result>;

public sealed class ReceiveCallGuestRemovedHandler(IReadRepository<Conversation> chats, IRepository<ExternalCallGuest> guests, ChatLive live, TimeProvider clock)
    : ICommandHandler<ReceiveCallGuestRemovedCommand, Result>
{
    public async ValueTask<Result> Handle(ReceiveCallGuestRemovedCommand command, CancellationToken ct)
    {
        var chat = await ExternalCallGuests.PairChatFromAsync(chats, command.PairId, command.FromTenant, command.FromUser, ct);
        if (chat is null) return Result.NotFound();
        // Their colleague is an incoming row here; one of ours is an outgoing row.
        var direction = command.TheirColleague ? GuestDirection.Incoming : GuestDirection.Outgoing;
        var row = (await guests.ListAsync(new CallGuestsOfPairSpec(command.PairId), ct))
            .FirstOrDefault(g => g.Direction == direction && g.UserId == command.GuestUserId && g.Status is GuestStatus.Pending or GuestStatus.Accepted);
        if (row is null) return Result.NotFound();
        row.Remove(clock.GetUtcNow());
        await guests.UpdateAsync(row, ct);
        if (chat.Members.FirstOrDefault()?.UserId is { } local) await live.CallGuestsAsync(local, ct);
        if (direction == GuestDirection.Outgoing) await live.CallGuestsAsync(row.UserId, ct);
        return Result.Success();
    }
}

/// <summary>The calls this person was added to as a colleague and may join.</summary>
public sealed record ListCallInvitationsQuery : ICommand<Result<IReadOnlyList<CallInvitationDto>>>;

public sealed class ListCallInvitationsHandler(IReadRepository<ExternalCallGuest> guests, IReadRepository<Conversation> chats, IAccessScopes access, IReadRepository<ExternalBlock>? blocks = null)
    : ICommandHandler<ListCallInvitationsQuery, Result<IReadOnlyList<CallInvitationDto>>>
{
    public async ValueTask<Result<IReadOnlyList<CallInvitationDto>>> Handle(ListCallInvitationsQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IReadOnlyList<CallInvitationDto>>.Unauthorized("Sign in first.");
        var list = new List<CallInvitationDto>();
        foreach (var row in await guests.ListAsync(new MyCallInvitationsSpec(me), ct))
        {
            var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(row.PairId)), ct);
            if (chat is not { Kind: ConversationKind.External }) continue;
            // A colleague who blocked the other organisation's person is not invited to a call with them.
            if (blocks is not null && chat.PeerTenantId is { Length: > 0 } t && chat.PeerUserId is { Length: > 0 } u
                && await blocks.FirstOrDefaultAsync(new BlockedSpec(me, t, u), ct) is not null) continue;
            list.Add(new CallInvitationDto(row.PairId, chat.PeerName ?? ""));
        }
        return Result<IReadOnlyList<CallInvitationDto>>.Success(list);
    }
}

/// <summary>
/// A colleague who was added (and accepted by the other side) joins the room of that pair. Their own organisation must allow group
/// calls too. The host mints the token (here when this is the host, else through the door); a colleague never gets admin rights.
/// </summary>
public sealed record JoinCallGuestRoomCommand(string PairId, string? Media) : ICommand<Result<RoomDto>>;

public sealed class JoinCallGuestRoomHandler(IReadRepository<ExternalCallGuest> guests, IReadRepository<Conversation> chats, IReadRepository<ExternalPolicy> policies,
    IExternalPeers peers, ITenantContext tenant, IAccessScopes access, ChatNames names, IOptions<ChatOptions> options, TimeProvider clock, ITenantDirectory? directory = null,
    IReadRepository<ExternalBlock>? blocks = null) : ICommandHandler<JoinCallGuestRoomCommand, Result<RoomDto>>
{
    public async ValueTask<Result<RoomDto>> Handle(JoinCallGuestRoomCommand command, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.CallsEnabled) return Result<RoomDto>.Forbidden("Calls are switched off.");
        if (!o.GroupCallsOn) return Result<RoomDto>.Forbidden("Group calls need a media server.");
        if (access.UserId is not { Length: > 0 } me || tenant.TenantId is not { Length: > 0 } mine) return Result<RoomDto>.Unauthorized("Sign in first.");
        var media = command.Media ?? "audio";
        if (!CallSignals.Media.Contains(media)) return Result<RoomDto>.Invalid(new ValidationError("A call is audio or video."));
        if (await guests.FirstOrDefaultAsync(new AcceptedOwnGuestSpec(me, command.PairId), ct) is null) return Result<RoomDto>.NotFound();
        var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(command.PairId)), ct);
        if (chat is not { Kind: ConversationKind.External } || chat.PeerTenantId is not { Length: > 0 } other) return Result<RoomDto>.NotFound();
        if (!ExternalPolicy.AllowsGroupCalls(await policies.FirstOrDefaultAsync(new PolicySpec(), ct), other)) return Result<RoomDto>.Forbidden(ExternalCallGuests.Off);
        // The colleague's own block list counts, not only the pair member's: someone who blocked that person is never put in a call with them.
        if (blocks is not null && chat.PeerUserId is { Length: > 0 } peerUser && await blocks.FirstOrDefaultAsync(new BlockedSpec(me, other, peerUser), ct) is not null)
            return Result<RoomDto>.Forbidden(ExternalCallGuests.Off);

        var who = (await names.ResolveAsync([me], ct)).GetValueOrDefault(me, me);
        if (LiveKit.HostTenant(mine, other) == mine)
        {
            var room = LiveKit.PairRoomName(mine, command.PairId);
            var token = LiveKit.Token(o, room, LiveKit.GuestIdentity(mine, me), who, admin: false, clock.GetUtcNow(), LiveKit.OrganisationOf(directory, mine));
            return Result<RoomDto>.Success(new RoomDto(o.SfuUrl!, token, room, o.SfuTokenMinutes * 60));
        }
        var answer = await peers.SendAsync(other, new RequestExternalRoomTokenCommand(command.PairId, mine, me, who, media), ct);
        return answer.IsSuccess ? Result<RoomDto>.Success(answer.Value) : Result<RoomDto>.Forbidden("The other organisation could not take the call.");
    }
}
