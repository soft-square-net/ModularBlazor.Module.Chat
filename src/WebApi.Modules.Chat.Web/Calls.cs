using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Calls;

namespace soft.square.net.WebApi.Modules.Chat.Web.Calls;

/// <summary>GET /calls/ice: the STUN/TURN servers (TURN credentials are time-limited) and how long a call rings.</summary>
public sealed class GetIce : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder calls) =>
        calls.MapGet("/ice", HandleAsync).RequirePermission(ChatPermissions.Call).WithName("Chat_GetIce");

    private static async Task<Results<Ok<IceDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, bool external = false) =>
        (await sender.Send(new GetIceQuery(external), ct)).ToOkResult();
}

public sealed record CallSignalRequest(int ConversationId, string CallId, string Type, string? Media, string? Payload);

/// <summary>POST /calls/signal: relays one call signal (ring, accept, decline, hangup, busy, offer, answer, candidate) to the other person of a direct chat. Nothing is stored.</summary>
public sealed class Signal : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder calls) =>
        calls.MapPost("/signal", HandleAsync).RequirePermission(ChatPermissions.Call).WithName("Chat_CallSignal");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(CallSignalRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CallSignalCommand(request.ConversationId, request.CallId, request.Type, request.Media, request.Payload), ct)).ToNoContentResult();
}

/// <summary>GET /calls/config: is calling on, and can groups call (a media server is configured). The page shows the group call button from this.</summary>
public sealed class GetCallConfig : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder calls) =>
        calls.MapGet("/config", HandleAsync).RequirePermission(ChatPermissions.Call).WithName("Chat_GetCallConfig");

    private static async Task<Results<Ok<CallConfigDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetCallConfigQuery(), ct)).ToOkResult();
}

public sealed record JoinRoomRequest(int ConversationId, string? Media, bool Ring);

/// <summary>POST /calls/room: joins or starts the call of a group or channel (T7). Returns where to connect and a short-lived token for that room.</summary>
public sealed class JoinRoom : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder calls) =>
        calls.MapPost("/room", HandleAsync).RequirePermission(ChatPermissions.Call).WithName("Chat_JoinRoom");

    private static async Task<Results<Ok<RoomDto>, ProblemHttpResult>> HandleAsync(JoinRoomRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new JoinRoomCommand(request.ConversationId, request.Media, request.Ring), ct)).ToOkResult();
}

public sealed record JoinGuestRoomRequest(string PairId, string? Media);

/// <summary>POST /calls/guest-room: a colleague who was added to the call of an external chat (and accepted by the other side) joins its room.</summary>
public sealed class JoinGuestRoom : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder calls) =>
        calls.MapPost("/guest-room", HandleAsync).RequirePermission(ChatPermissions.Call).WithName("Chat_JoinGuestRoom");

    private static async Task<Results<Ok<RoomDto>, ProblemHttpResult>> HandleAsync(JoinGuestRoomRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new JoinCallGuestRoomCommand(request.PairId, request.Media), ct)).ToOkResult();
}

/// <summary>GET /calls/history/{conversationId}: the latest group calls of a chat.</summary>
public sealed class ListCalls : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder calls) =>
        calls.MapGet("/history/{conversationId:int}", HandleAsync).RequirePermission(ChatPermissions.Call).WithName("Chat_ListCalls");

    private static async Task<Results<Ok<IReadOnlyList<CallDto>>, ProblemHttpResult>> HandleAsync(int conversationId, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListCallsQuery(conversationId), ct)).ToOkResult();
}

/// <summary>
/// POST /calls/webhook: the media server reports a room starting, a person joining and the room ending. Anonymous and without a tenant on
/// the request: the signature (signed with the API secret, carrying the hash of the body) is the proof, and the tenant is read from the
/// room name, then the event runs in that tenant's scope. Always answers 200 for events it does not use, or the media server retries.
/// </summary>
public sealed class CallWebhook : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder calls) =>
        calls.MapPost("/webhook", HandleAsync).TenantOptional().AllowAnonymous().ExcludeFromDescription().WithName("Chat_CallWebhook");

    private static async Task<IResult> HandleAsync(HttpRequest http, IOptions<ChatOptions> options, ITenantDirectory tenants, IServiceProvider services,
        TimeProvider clock, CancellationToken ct)
    {
        if (!options.Value.GroupCallsOn) return Results.NotFound();
        using var reader = new StreamReader(http.Body, System.Text.Encoding.UTF8);
        var body = await reader.ReadToEndAsync(ct);
        var auth = http.Headers.Authorization.ToString();
        if (!LiveKit.VerifyWebhook(options.Value, auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..] : auth, body)) return Results.Unauthorized();

        System.Text.Json.JsonElement root;
        try { root = System.Text.Json.JsonDocument.Parse(body).RootElement; }
        catch (System.Text.Json.JsonException) { return Results.BadRequest(); }
        var name = root.TryGetProperty("event", out var e) ? e.GetString() : null;
        if (name is not ("room_started" or "participant_joined" or "participant_left" or "room_finished")) return Results.Ok();
        if (!root.TryGetProperty("room", out var room)) return Results.Ok();
        var roomName = room.TryGetProperty("name", out var n) ? n.GetString() : null;
        var user = root.TryGetProperty("participant", out var p) && p.TryGetProperty("identity", out var id) ? id.GetString() : null;
        var inRoom = room.TryGetProperty("numParticipants", out var count) && count.TryGetInt32(out var c) ? c : (room.TryGetProperty("num_participants", out var c2) && c2.TryGetInt32(out var c3) ? c3 : 0);
        if (LiveKit.ParsePairRoom(roomName) is { } pairRoom)
        {
            // The room of an external chat: the host organisation, read from the room name, keeps the record and hands it to the other side.
            if (tenants.Find(pairRoom.Host) is not { IsActive: true } host) return Results.Ok();
            var who = p.ValueKind == System.Text.Json.JsonValueKind.Object && p.TryGetProperty("name", out var nm) ? nm.GetString() : null;
            await using var hostScope = services.CreateTenantScope(host);
            await hostScope.ServiceProvider.GetRequiredService<ISender>().Send(new RecordPairCallEventCommand(name, pairRoom.Pair, user, who, inRoom, clock.GetUtcNow()), ct);
            return Results.Ok();
        }
        if (LiveKit.ParseRoom(roomName) is not { } parsed) return Results.Ok();
        if (tenants.Find(parsed.Tenant) is not { IsActive: true } tenant) return Results.Ok();
        await using var scope = services.CreateTenantScope(tenant);
        await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RecordCallEventCommand(name, parsed.Conversation, user, inRoom, clock.GetUtcNow()), ct);
        return Results.Ok();
    }
}
