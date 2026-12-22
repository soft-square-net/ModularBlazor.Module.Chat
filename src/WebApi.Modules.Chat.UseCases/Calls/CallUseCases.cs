using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Calls;

/// <summary>One ICE server for the browser's RTCPeerConnection.</summary>
public sealed record IceServerDto(string[] Urls, string? Username, string? Credential);

/// <param name="RelayOnly">True for calls with another organisation: the browser must use only the relay, so neither side learns the other's network address.</param>
public sealed record IceDto(IReadOnlyList<IceServerDto> Servers, int RingSeconds, bool RelayOnly = false);

public sealed record GetIceQuery(bool External = false) : IQuery<Result<IceDto>>;

/// <summary>The STUN/TURN servers to use. TURN credentials are made here, time-limited, from the shared secret (the coturn REST scheme).</summary>
public sealed class GetIceHandler(IAccessScopes access, IOptions<ChatOptions> options, TimeProvider clock) : IQueryHandler<GetIceQuery, Result<IceDto>>
{
    public ValueTask<Result<IceDto>> Handle(GetIceQuery query, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.CallsEnabled) return ValueTask.FromResult(Result<IceDto>.Forbidden("Calls are switched off."));
        if (access.UserId is not { Length: > 0 } me) return ValueTask.FromResult(Result<IceDto>.Unauthorized("Sign in first."));
        var hasTurn = o.TurnUrls.Length > 0 && !string.IsNullOrEmpty(o.TurnSecret);
        if (query.External && !hasTurn) return ValueTask.FromResult(Result<IceDto>.Forbidden("Calls with other organisations need a relay (TURN) server."));
        var servers = new List<IceServerDto>();
        if (o.StunUrls.Length > 0 && !query.External) servers.Add(new IceServerDto(o.StunUrls, null, null));
        if (hasTurn)
        {
            var expires = clock.GetUtcNow().AddMinutes(Math.Max(1, o.TurnMinutes)).ToUnixTimeSeconds();
            var user = $"{expires}:{me}";
            var password = Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(o.TurnSecret), Encoding.UTF8.GetBytes(user)));
            servers.Add(new IceServerDto(o.TurnUrls, user, password));
        }
        return ValueTask.FromResult(Result<IceDto>.Success(new IceDto(servers, o.RingSeconds, query.External)));
    }
}

/// <summary>What a call signal is. <c>ring</c> starts a call (carries the media: audio or video), <c>accept</c> / <c>decline</c> / <c>hangup</c> end the ring or the call, <c>offer</c> / <c>answer</c> / <c>candidate</c> carry the WebRTC negotiation.</summary>
public static class CallSignals
{
    public static readonly string[] Types = ["ring", "accept", "decline", "hangup", "busy", "offer", "answer", "candidate"];
    public static readonly string[] Media = ["audio", "video"];
    public const int PayloadMax = 16_000;
}

public sealed record CallSignalCommand(int ConversationId, string CallId, string Type, string? Media, string? Payload) : ICommand<Result>;

public static class CallSignalRules
{
    /// <summary>Null when the signal is well formed.</summary>
    public static Result? Check(string type, string callId, string? media, string? payload)
    {
        if (!CallSignals.Types.Contains(type)) return Result.Invalid(new ValidationError("Unknown call signal."));
        if (callId is not { Length: >= 8 and <= 64 } || !callId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            return Result.Invalid(new ValidationError("Bad call id."));
        if (type == "ring" && !CallSignals.Media.Contains(media ?? "")) return Result.Invalid(new ValidationError("A call is audio or video."));
        if ((payload?.Length ?? 0) > CallSignals.PayloadMax) return Result.Invalid(new ValidationError("The signal is too large."));
        return null;
    }
}

/// <summary>
/// Relays a signal to the other person of a direct chat, on their live topic. Nothing is stored: the server never sees the
/// media (it flows browser to browser or through the TURN server), only these small negotiation messages. Direct chats of the
/// tenant, and (T5b) external chats with a person of another organisation, where the signal goes through the module's
/// single door between tenants and both organisations must allow calls and the relay (TURN) must be configured, so the media
/// is relayed and neither person learns the other's network address. No groups.
/// </summary>
public sealed class CallSignalHandler(IReadRepository<Conversation> chats, IAccessScopes access, ChatLive live, IOptions<ChatOptions> options,
    ITenantContext tenant, IExternalPeers peers, IReadRepository<ExternalPolicy> policies)
    : ICommandHandler<CallSignalCommand, Result>
{
    public async ValueTask<Result> Handle(CallSignalCommand command, CancellationToken ct)
    {
        if (!options.Value.CallsEnabled) return Result.Forbidden("Calls are switched off.");
        if (access.UserId is not { Length: > 0 } me) return Result.Unauthorized("Sign in first.");
        if (CallSignalRules.Check(command.Type, command.CallId, command.Media, command.Payload) is { } bad) return bad;
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat is null || !chat.HasMember(me)) return Result.NotFound("Conversation not found.");
        if (chat.Kind == ConversationKind.External) return await ToOtherOrganisationAsync(chat, me, command, ct);
        if (chat.Kind != ConversationKind.Direct) return Result.Invalid(new ValidationError("Calls are for direct chats."));
        await live.CallAsync(chat, me, new { conversationId = chat.Id, from = me, callId = command.CallId, type = command.Type, media = command.Media, payload = command.Payload });
        return Result.Success();
    }

    private async Task<Result> ToOtherOrganisationAsync(Conversation chat, string me, CallSignalCommand command, CancellationToken ct)
    {
        if (chat.PeerTenantId is not { Length: > 0 } other || tenant.TenantId is not { Length: > 0 } mine) return Result.NotFound("Conversation not found.");
        if (!ExternalPolicy.AllowsCalls(await policies.FirstOrDefaultAsync(new PolicySpec(), ct), other))
            return Result.Forbidden("Calls with other organisations are switched off for your organisation, or for that one.");
        if (!HasRelay(options.Value)) return Result.Forbidden("Calls with other organisations need a relay (TURN) server.");
        var result = await peers.SendAsync(other, new ReceiveExternalCallSignalCommand(chat.Key[2..], mine, me, command.CallId, command.Type, command.Media, command.Payload), ct);
        return result.IsSuccess ? Result.Success() : Result.Forbidden("The other organisation could not take the call.");
    }

    public static bool HasRelay(ChatOptions o) => o.TurnUrls.Length > 0 && !string.IsNullOrEmpty(o.TurnSecret);
}

/// <summary>A call signal from the other tenant (internal: only the module's own door calls it). Checked like an incoming message: the chat's recorded peer, both policies, the block list.</summary>
public sealed record ReceiveExternalCallSignalCommand(string PairId, string FromTenant, string FromUser, string CallId, string Type, string? Media, string? Payload)
    : ICommand<Result<bool>>;

public sealed class ReceiveExternalCallSignalHandler(IReadRepository<Conversation> chats, IReadRepository<ExternalPolicy> policies, IReadRepository<ExternalBlock> blocks,
    ChatLive live, IOptions<ChatOptions> options) : ICommandHandler<ReceiveExternalCallSignalCommand, Result<bool>>
{
    public async ValueTask<Result<bool>> Handle(ReceiveExternalCallSignalCommand command, CancellationToken ct)
    {
        if (!options.Value.CallsEnabled || !CallSignalHandler.HasRelay(options.Value)) return Result<bool>.Forbidden();
        if (CallSignalRules.Check(command.Type, command.CallId, command.Media, command.Payload) is not null) return Result<bool>.Invalid(new ValidationError("Bad call signal."));
        var chat = await chats.FirstOrDefaultAsync(new ConversationByKeySpec(Conversation.ExternalKey(command.PairId)), ct);
        if (chat is null || chat.Kind != ConversationKind.External || chat.PeerTenantId != command.FromTenant || chat.PeerUserId != command.FromUser) return Result<bool>.NotFound();
        if (!ExternalPolicy.AllowsCalls(await policies.FirstOrDefaultAsync(new PolicySpec(), ct), command.FromTenant)) return Result<bool>.Forbidden();
        var local = chat.Members.FirstOrDefault()?.UserId;
        if (local is null || await blocks.FirstOrDefaultAsync(new BlockedSpec(local, command.FromTenant, command.FromUser), ct) is not null) return Result<bool>.Forbidden();
        await live.CallAsync(chat, command.FromUser, new { conversationId = chat.Id, from = command.FromUser, callId = command.CallId, type = command.Type, media = command.Media, payload = command.Payload });
        return true;
    }
}
