using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

namespace soft.square.net.WebApi.Modules.Chat.UseCases.Calls;

/// <summary>One ICE server for the browser's RTCPeerConnection.</summary>
public sealed record IceServerDto(string[] Urls, string? Username, string? Credential);

public sealed record IceDto(IReadOnlyList<IceServerDto> Servers, int RingSeconds);

public sealed record GetIceQuery : IQuery<Result<IceDto>>;

/// <summary>The STUN/TURN servers to use. TURN credentials are made here, time-limited, from the shared secret (the coturn REST scheme).</summary>
public sealed class GetIceHandler(IAccessScopes access, IOptions<ChatOptions> options, TimeProvider clock) : IQueryHandler<GetIceQuery, Result<IceDto>>
{
    public ValueTask<Result<IceDto>> Handle(GetIceQuery query, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.CallsEnabled) return ValueTask.FromResult(Result<IceDto>.Forbidden("Calls are switched off."));
        if (access.UserId is not { Length: > 0 } me) return ValueTask.FromResult(Result<IceDto>.Unauthorized("Sign in first."));
        var servers = new List<IceServerDto>();
        if (o.StunUrls.Length > 0) servers.Add(new IceServerDto(o.StunUrls, null, null));
        if (o.TurnUrls.Length > 0 && !string.IsNullOrEmpty(o.TurnSecret))
        {
            var expires = clock.GetUtcNow().AddMinutes(Math.Max(1, o.TurnMinutes)).ToUnixTimeSeconds();
            var user = $"{expires}:{me}";
            var password = Convert.ToBase64String(HMACSHA1.HashData(Encoding.UTF8.GetBytes(o.TurnSecret), Encoding.UTF8.GetBytes(user)));
            servers.Add(new IceServerDto(o.TurnUrls, user, password));
        }
        return ValueTask.FromResult(Result<IceDto>.Success(new IceDto(servers, o.RingSeconds)));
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

/// <summary>
/// Relays a signal to the other person of a direct chat, on their live topic. Nothing is stored: the server never sees the
/// media (it flows browser to browser or through the TURN server), only these small negotiation messages. Only direct chats
/// between two members of the tenant: no groups, no external chats (T5b).
/// </summary>
public sealed class CallSignalHandler(IReadRepository<Conversation> chats, IAccessScopes access, ChatLive live, IOptions<ChatOptions> options)
    : ICommandHandler<CallSignalCommand, Result>
{
    public async ValueTask<Result> Handle(CallSignalCommand command, CancellationToken ct)
    {
        if (!options.Value.CallsEnabled) return Result.Forbidden("Calls are switched off.");
        if (access.UserId is not { Length: > 0 } me) return Result.Unauthorized("Sign in first.");
        if (!CallSignals.Types.Contains(command.Type)) return Result.Invalid(new ValidationError("Unknown call signal."));
        if (command.CallId is not { Length: >= 8 and <= 64 } || !command.CallId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            return Result.Invalid(new ValidationError("Bad call id."));
        if (command.Type == "ring" && !CallSignals.Media.Contains(command.Media ?? "")) return Result.Invalid(new ValidationError("A call is audio or video."));
        if ((command.Payload?.Length ?? 0) > CallSignals.PayloadMax) return Result.Invalid(new ValidationError("The signal is too large."));
        var chat = await chats.FirstOrDefaultAsync(new ConversationByIdSpec(command.ConversationId), ct);
        if (chat is null || !chat.HasMember(me)) return Result.NotFound("Conversation not found.");
        if (chat.Kind != ConversationKind.Direct) return Result.Invalid(new ValidationError("Calls are for direct chats."));
        await live.CallAsync(chat, me, new { conversationId = chat.Id, from = me, callId = command.CallId, type = command.Type, media = command.Media, payload = command.Payload });
        return Result.Success();
    }
}
