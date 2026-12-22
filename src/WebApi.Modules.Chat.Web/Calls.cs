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
