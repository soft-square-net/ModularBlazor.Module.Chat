using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.External;

// ---- Tenant policy (administrators) -------------------------------------------------------------------------------

public sealed record GetExternalPolicyQuery : ICommand<Result<ExternalPolicyDto>>;

public sealed class GetExternalPolicyHandler(IRepository<ExternalPolicy> policies) : ICommandHandler<GetExternalPolicyQuery, Result<ExternalPolicyDto>>
{
    public async ValueTask<Result<ExternalPolicyDto>> Handle(GetExternalPolicyQuery query, CancellationToken ct) =>
        await policies.FirstOrDefaultAsync(new PolicySpec(), ct) is { } p
            ? new ExternalPolicyDto(p.Enabled, p.Mode.ToString().ToLowerInvariant(), p.Tenants, p.AllowCalls, p.AllowGroupCalls)
            : new ExternalPolicyDto(false, "open", []);
}

public sealed record SetExternalPolicyCommand(bool Enabled, string Mode, IReadOnlyList<string>? Tenants, bool AllowCalls = false, bool AllowGroupCalls = false) : ICommand<Result<ExternalPolicyDto>>;

public sealed class SetExternalPolicyHandler(IRepository<ExternalPolicy> policies) : ICommandHandler<SetExternalPolicyCommand, Result<ExternalPolicyDto>>
{
    public async ValueTask<Result<ExternalPolicyDto>> Handle(SetExternalPolicyCommand command, CancellationToken ct)
    {
        if (!Enum.TryParse<ExternalMode>(command.Mode, ignoreCase: true, out var mode)) return Result<ExternalPolicyDto>.Invalid(new ValidationError("Mode", "Use open, allowlist or denylist."));
        var policy = await policies.FirstOrDefaultAsync(new PolicySpec(), ct);
        var isNew = policy is null;
        policy ??= new ExternalPolicy();
        policy.Set(command.Enabled, mode, command.Tenants, command.AllowCalls, command.AllowGroupCalls);
        if (isNew) await policies.AddAsync(policy, ct); else await policies.UpdateAsync(policy, ct);
        return new ExternalPolicyDto(policy.Enabled, policy.Mode.ToString().ToLowerInvariant(), policy.Tenants, policy.AllowCalls, policy.AllowGroupCalls);
    }
}

// ---- The caller's own settings: a handle and whether others can find them -------------------------------------------

public sealed record GetChatProfileQuery : ICommand<Result<ChatProfileDto>>;

public sealed class GetChatProfileHandler(IRepository<ChatProfile> profiles, IRepository<ExternalPolicy> policies, IAccessScopes access)
    : ICommandHandler<GetChatProfileQuery, Result<ChatProfileDto>>
{
    public async ValueTask<Result<ChatProfileDto>> Handle(GetChatProfileQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<ChatProfileDto>.Unauthorized("Sign in first.");
        var profile = await profiles.FirstOrDefaultAsync(new ProfileOfSpec(me), ct);
        var policy = await policies.FirstOrDefaultAsync(new PolicySpec(), ct);
        return new ChatProfileDto(profile?.Handle ?? "", profile?.Discoverable == true, policy?.Enabled == true);
    }
}

public sealed record SetChatProfileCommand(string? Handle, bool Discoverable) : ICommand<Result<ChatProfileDto>>;

public sealed class SetChatProfileHandler(IRepository<ChatProfile> profiles, IRepository<ExternalPolicy> policies, IExternalPeers peers, ITenantContext tenant, IAccessScopes access)
    : ICommandHandler<SetChatProfileCommand, Result<ChatProfileDto>>
{
    public async ValueTask<Result<ChatProfileDto>> Handle(SetChatProfileCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<ChatProfileDto>.Unauthorized("Sign in first.");
        var policy = await policies.FirstOrDefaultAsync(new PolicySpec(), ct);
        if (command.Discoverable && policy?.Enabled != true)
            return Result<ChatProfileDto>.Conflict("Chats with other organisations are switched off for your organisation.");

        var handle = ChatProfile.NormalizeHandle(command.Handle);
        var profile = await profiles.FirstOrDefaultAsync(new ProfileOfSpec(me), ct);
        var isNew = profile is null;
        profile ??= new ChatProfile(me);
        profile.Set(handle, command.Discoverable); // validates the handle

        if (handle.Length > 0 && command.Discoverable)
        {
            // A handle is a username across organisations: one person each. Looked for here and in the other tenants (best effort: two people choosing at once can still collide).
            var here = await profiles.FirstOrDefaultAsync(new ProfileByHandleSpec(handle), ct);
            if (here is not null && here.UserId != me) return Result<ChatProfileDto>.Conflict("This handle is taken. Choose another.");
            foreach (var other in peers.OtherTenantIds(tenant.TenantId ?? ""))
            {
                var found = await peers.SendAsync(other, new FindHandleQuery(handle), ct);
                if (found.IsSuccess && found.Value.UserId is { Length: > 0 } holder && holder != me)
                    return Result<ChatProfileDto>.Conflict("This handle is taken. Choose another.");
            }
        }
        if (isNew) await profiles.AddAsync(profile, ct); else await profiles.UpdateAsync(profile, ct);
        return new ChatProfileDto(profile.Handle, profile.Discoverable, policy?.Enabled == true);
    }
}

/// <summary>Run in another tenant's scope: who, if anyone, is discoverable there under this handle. (Internal: no endpoint takes it.)</summary>
public sealed record FindHandleQuery(string Handle) : ICommand<Result<HandleHolder>>;

public sealed record HandleHolder(string? UserId);

public sealed class FindHandleHandler(IRepository<ChatProfile> profiles, IRepository<ExternalPolicy> policies) : ICommandHandler<FindHandleQuery, Result<HandleHolder>>
{
    public async ValueTask<Result<HandleHolder>> Handle(FindHandleQuery query, CancellationToken ct)
    {
        var profile = await profiles.FirstOrDefaultAsync(new ProfileByHandleSpec(query.Handle), ct);
        return new HandleHolder(profile?.Discoverable == true ? profile.UserId : null);
    }
}

// ---- Invitations ------------------------------------------------------------------------------------------------------

/// <summary>
/// Asks to chat with the person who chose this handle in another tenant. The answer is the same whether or not anyone was
/// reached, so the request cannot be used to find out who exists: a name is shown to the inviter only after an accept.
/// Needs both tenants' policies, the person to be discoverable and not to have blocked the inviter; at most 10 a hour.
/// </summary>
public sealed record SendInvitationCommand(string Handle, string? Note) : ICommand<Result<InvitationSent>>;

public sealed class SendInvitationHandler(IRepository<ExternalInvitation> invitations, IRepository<ExternalPolicy> policies, IExternalPeers peers, ITenantContext tenant,
    IAccessScopes access, ChatNames names, TimeProvider clock) : ICommandHandler<SendInvitationCommand, Result<InvitationSent>>
{
    public const int PerHour = 10;
    public const string Answer = "If this person can be reached, we sent them your invitation. You will see the chat here if they accept.";

    public async ValueTask<Result<InvitationSent>> Handle(SendInvitationCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me || tenant.TenantId is not { } mine) return Result<InvitationSent>.Unauthorized("Sign in first.");
        var policy = await policies.FirstOrDefaultAsync(new PolicySpec(), ct);
        if (policy?.Enabled != true) return Result<InvitationSent>.Conflict("Chats with other organisations are switched off for your organisation.");

        var now = clock.GetUtcNow();
        var note = ExternalInvitation.CleanNote(command.Note);
        var recent = (await invitations.ListAsync(new InvitationsOfSpec(me), ct))
            .Count(i => i.Direction == InvitationDirection.Outgoing && now - i.CreatedAt < TimeSpan.FromHours(1));
        if (recent >= PerHour) return Result<InvitationSent>.Conflict("Too many invitations just now. Try again later.");

        var handle = ChatProfile.NormalizeHandle(command.Handle);
        var pairId = Guid.NewGuid().ToString("N");
        string? hitTenant = null, hitUser = null;
        if (ChatProfile.IsValidHandle(handle))
        {
            var myName = (await names.ResolveAsync([me], ct)).GetValueOrDefault(me, me);
            foreach (var other in peers.OtherTenantIds(mine))
            {
                if (!policy.Allows(other)) continue;
                var reached = await peers.SendAsync(other, new ReceiveInvitationCommand(pairId, mine, me, myName, handle, note), ct);
                if (reached.IsSuccess && reached.Value.UserId is { Length: > 0 } user) { hitTenant = other; hitUser = user; break; }
            }
        }
        await invitations.AddAsync(ExternalInvitation.Outgoing(pairId, me, hitTenant, hitUser, note, now), ct);
        return new InvitationSent(Answer);
    }
}

/// <summary>Run in the invited person's tenant: records an incoming invitation when everything allows it. (Internal.)</summary>
public sealed record ReceiveInvitationCommand(string PairId, string FromTenant, string FromUser, string FromName, string Handle, string Note) : ICommand<Result<HandleHolder>>;

public sealed class ReceiveInvitationHandler(IRepository<ChatProfile> profiles, IRepository<ExternalPolicy> policies, IRepository<ExternalBlock> blocks,
    IRepository<ExternalInvitation> invitations, ChatLive live, TimeProvider clock) : ICommandHandler<ReceiveInvitationCommand, Result<HandleHolder>>
{
    public async ValueTask<Result<HandleHolder>> Handle(ReceiveInvitationCommand command, CancellationToken ct)
    {
        var none = new HandleHolder(null);
        var policy = await policies.FirstOrDefaultAsync(new PolicySpec(), ct);
        if (!ExternalPolicy.Allows(policy, command.FromTenant)) return none;
        var profile = await profiles.FirstOrDefaultAsync(new ProfileByHandleSpec(command.Handle), ct);
        if (profile is not { Discoverable: true } || (profile.UserId == command.FromUser)) return none;
        if (await blocks.FirstOrDefaultAsync(new BlockedSpec(profile.UserId, command.FromTenant, command.FromUser), ct) is not null) return none;

        var now = clock.GetUtcNow();
        var already = (await invitations.ListAsync(new InvitationsOfSpec(profile.UserId), ct))
            .Any(i => i.Direction == InvitationDirection.Incoming && i.OtherTenantId == command.FromTenant && i.OtherUserId == command.FromUser && i.IsOpen(now));
        if (!already)
        {
            await invitations.AddAsync(ExternalInvitation.Incoming(command.PairId, profile.UserId, command.FromTenant, command.FromUser, command.FromName, command.Note, now), ct);
            await live.InvitationAsync(profile.UserId, ct);
        }
        return new HandleHolder(profile.UserId);
    }
}

public sealed record ListInvitationsQuery : ICommand<Result<IReadOnlyList<InvitationDto>>>;

public sealed class ListInvitationsHandler(IRepository<ExternalInvitation> invitations, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<ListInvitationsQuery, Result<IReadOnlyList<InvitationDto>>>
{
    public async ValueTask<Result<IReadOnlyList<InvitationDto>>> Handle(ListInvitationsQuery query, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IReadOnlyList<InvitationDto>>.Unauthorized("Sign in first.");
        var now = clock.GetUtcNow();
        var open = (await invitations.ListAsync(new InvitationsOfSpec(me), ct)).Where(i => i.IsOpen(now));
        return Result<IReadOnlyList<InvitationDto>>.Success([.. open.Select(i => new InvitationDto(i.Id, i.Direction.ToString().ToLowerInvariant(),
            i.Direction == InvitationDirection.Incoming ? i.OtherName : "", i.Note, i.CreatedAt, i.CreatedAt + ExternalInvitation.Lifetime))]);
    }
}

/// <summary>The invited person answers: "accept", "decline" or "block". Only an accept is ever told to the inviter.</summary>
public sealed record AnswerInvitationCommand(int Id, string Action) : ICommand<Result<ConversationDto?>>;

public sealed class AnswerInvitationHandler(IRepository<ExternalInvitation> invitations, IRepository<Conversation> chats, IRepository<ExternalPolicy> policies,
    IRepository<ExternalBlock> blocks, IExternalPeers peers, ITenantContext tenant, IAccessScopes access, ChatNames names, ChatLive live, TimeProvider clock)
    : ICommandHandler<AnswerInvitationCommand, Result<ConversationDto?>>
{
    public async ValueTask<Result<ConversationDto?>> Handle(AnswerInvitationCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me || tenant.TenantId is not { } mine) return Result<ConversationDto?>.Unauthorized("Sign in first.");
        var invitation = await invitations.FirstOrDefaultAsync(new InvitationByIdSpec(command.Id, me), ct);
        if (invitation is null || invitation.Direction != InvitationDirection.Incoming) return Result<ConversationDto?>.NotFound("Invitation not found.");
        var now = clock.GetUtcNow();

        switch (command.Action.Trim().ToLowerInvariant())
        {
            case "decline":
                invitation.Decline(now);
                await invitations.UpdateAsync(invitation, ct);
                return Result<ConversationDto?>.Success(null);
            case "block":
                invitation.Block(now);
                await invitations.UpdateAsync(invitation, ct);
                if (await blocks.FirstOrDefaultAsync(new BlockedSpec(me, invitation.OtherTenantId, invitation.OtherUserId), ct) is null)
                    await blocks.AddAsync(new ExternalBlock(me, invitation.OtherTenantId, invitation.OtherUserId, now), ct);
                return Result<ConversationDto?>.Success(null);
            case "accept":
                break;
            default:
                return Result<ConversationDto?>.Invalid(new ValidationError("Action", "Use accept, decline or block."));
        }

        if (!invitation.IsOpen(now)) return Result<ConversationDto?>.Conflict("This invitation is no longer open.");
        var policy = await policies.FirstOrDefaultAsync(new PolicySpec(), ct);
        if (!ExternalPolicy.Allows(policy, invitation.OtherTenantId)) return Result<ConversationDto?>.Conflict("Chats with that organisation are not allowed for your organisation.");

        // The inviter's tenant first: if it cannot be reached nothing changes here and the invitation stays open.
        var myName = (await names.ResolveAsync([me], ct)).GetValueOrDefault(me, me);
        var told = await peers.SendAsync(invitation.OtherTenantId, new ReceiveAcceptedCommand(invitation.PairId, mine, me, myName), ct);
        if (!told.IsSuccess) return Result<ConversationDto?>.Conflict("The other organisation could not be reached just now. Try again in a moment.");

        invitation.Accept(now);
        await invitations.UpdateAsync(invitation, ct);
        var chat = Conversation.StartExternal(me, invitation.PairId, invitation.OtherTenantId, invitation.OtherUserId, invitation.OtherName, now);
        await chats.AddAsync(chat, ct);
        return Result<ConversationDto?>.Success(ConversationDto.From(chat, me, new Dictionary<string, string>()));
    }
}

/// <summary>Run in the inviter's tenant when the invitation was accepted: the inviter's copy of the chat appears. (Internal.)</summary>
public sealed record ReceiveAcceptedCommand(string PairId, string FromTenant, string FromUser, string FromName) : ICommand<Result>;

public sealed class ReceiveAcceptedHandler(IRepository<ExternalInvitation> invitations, IRepository<Conversation> chats, IRepository<ExternalPolicy> policies,
    ChatLive live, TimeProvider clock) : ICommandHandler<ReceiveAcceptedCommand, Result>
{
    public async ValueTask<Result> Handle(ReceiveAcceptedCommand command, CancellationToken ct)
    {
        var invitation = await invitations.FirstOrDefaultAsync(new InvitationByPairSpec(command.PairId, InvitationDirection.Outgoing), ct);
        if (invitation is null) return Result.NotFound();
        // Only the person this invitation reached can accept it.
        if (invitation.OtherTenantId != command.FromTenant || invitation.OtherUserId != command.FromUser) return Result.Forbidden();
        var policy = await policies.FirstOrDefaultAsync(new PolicySpec(), ct);
        if (!ExternalPolicy.Allows(policy, command.FromTenant)) return Result.Forbidden();
        if (invitation.Status == InvitationStatus.Accepted) return Result.Success(); // told twice

        var now = clock.GetUtcNow();
        if (invitation.IsExpired(now)) return Result.Conflict("The invitation has lapsed.");
        invitation.Accepted(command.FromTenant, command.FromUser, command.FromName, now);
        await invitations.UpdateAsync(invitation, ct);
        var chat = Conversation.StartExternal(invitation.LocalUserId, command.PairId, command.FromTenant, command.FromUser, command.FromName, now);
        await chats.AddAsync(chat, ct);
        await live.NewConversationAsync(chat, ct);
        return Result.Success();
    }
}

// ---- Messages between the two copies ----------------------------------------------------------------------------------

/// <summary>
/// Run in the other tenant's scope: a new message, an edit or a removal of one, by <see cref="ExternalId"/>. It is checked
/// against the chat's recorded peer (tenant and person), both tenants' policies and the block list; repeating it changes nothing. (Internal.)
/// </summary>
public sealed record ReceiveExternalMessageCommand(string PairId, string FromTenant, string FromUser, string ExternalId, string Text, bool Deleted, DateTimeOffset CreatedAt)
    : ICommand<Result<long>>;

public sealed class ReceiveExternalMessageHandler(IRepository<Conversation> chats, IRepository<Message> messages, IRepository<ExternalPolicy> policies,
    IRepository<ExternalBlock> blocks, ChatLive live, TimeProvider clock) : ICommandHandler<ReceiveExternalMessageCommand, Result<long>>
{
    public async ValueTask<Result<long>> Handle(ReceiveExternalMessageCommand command, CancellationToken ct)
    {
        var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(command.PairId)), ct);
        if (chat is null || chat.Kind != ConversationKind.External || chat.PeerTenantId != command.FromTenant || chat.PeerUserId != command.FromUser)
            return Result<long>.NotFound();
        var policy = await policies.FirstOrDefaultAsync(new PolicySpec(), ct);
        if (!ExternalPolicy.Allows(policy, command.FromTenant)) return Result<long>.Forbidden();
        var local = chat.Members.FirstOrDefault()?.UserId;
        if (local is not null && await blocks.FirstOrDefaultAsync(new BlockedSpec(local, command.FromTenant, command.FromUser), ct) is not null) return Result<long>.Forbidden();

        var existing = await messages.FirstOrDefaultAsync(new MessageByExternalIdSpec(chat.Id, command.ExternalId), ct);
        var message = chat.ReceiveExternal(existing, command.ExternalId, command.Text, command.Deleted, command.CreatedAt, clock.GetUtcNow());
        if (existing is null)
        {
            await messages.AddAsync(message, ct);
            await live.MessageAsync(chat, message, ct);
        }
        else
        {
            await messages.UpdateAsync(message, ct);
            await chats.UpdateAsync(chat, ct);
            await live.ChangedAsync(chat, message, ct);
        }
        return message.Seq;
    }
}

/// <summary>The outbox: sends what an external chat could not deliver earlier (the other tenant was down, or switched chats off).</summary>
public sealed record PushPendingExternalCommand(int Batch = 100) : ICommand<Result<int>>;

public sealed class PushPendingExternalHandler(IRepository<Message> messages, IRepository<Conversation> chats, ExternalSync sync) : ICommandHandler<PushPendingExternalCommand, Result<int>>
{
    public async ValueTask<Result<int>> Handle(PushPendingExternalCommand command, CancellationToken ct)
    {
        var pending = await messages.ListAsync(new PendingExternalMessagesSpec(Math.Clamp(command.Batch, 1, 500)), ct);
        var delivered = 0;
        foreach (var message in pending)
        {
            var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(message.ConversationId), ct);
            if (chat is not null && await sync.PushAsync(chat, message, ct)) delivered++;
        }
        return delivered;
    }
}
