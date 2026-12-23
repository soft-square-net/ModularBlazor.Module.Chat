using soft.square.net.WebApi.Modules.Chat.UseCases.Calls;

namespace soft.square.net.WebApi.Modules.Chat.Web.External;

/// <summary>POST /external/call-guests: the pair member proposes colleagues of their own organisation for the group call of an external chat (the other organisation's pair member must agree).</summary>
public sealed class AddCallGuests : IEndpoint
{
    /// <summary>The request body: the external chat and up to 5 colleagues' user ids.</summary>
    public sealed record CallGuestsBody(int ConversationId, IReadOnlyList<string> UserIds);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapPost("/call-guests", HandleAsync).RequirePermission(ChatPermissions.Call).WithName("Chat_AddCallGuests");

    private static async Task<Results<Ok<IReadOnlyList<CallGuestDto>>, ProblemHttpResult>> HandleAsync(CallGuestsBody request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new AddCallGuestsCommand(request.ConversationId, request.UserIds), ct)).ToOkResult();
}

/// <summary>GET /external/call-guests/{conversationId}: the colleagues added to (or proposed for) the call of an external chat.</summary>
public sealed class ListCallGuests : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapGet("/call-guests/{conversationId:int}", HandleAsync).RequirePermission(ChatPermissions.Call).WithName("Chat_ListCallGuests");

    private static async Task<Results<Ok<IReadOnlyList<CallGuestDto>>, ProblemHttpResult>> HandleAsync(int conversationId, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListCallGuestsQuery(conversationId), ct)).ToOkResult();
}

/// <summary>POST /external/call-guests/{id}/accept: agree that a colleague of the other organisation joins the call.</summary>
public sealed class AcceptCallGuest : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapPost("/call-guests/{id:int}/accept", HandleAsync).RequirePermission(ChatPermissions.Call).WithName("Chat_AcceptCallGuest");

    private static async Task<Results<Ok<CallGuestDto>, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new AnswerCallGuestCommand(id, true), ct)).ToOkResult();
}

/// <summary>POST /external/call-guests/{id}/decline: do not let that colleague of the other organisation join.</summary>
public sealed class DeclineCallGuest : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapPost("/call-guests/{id:int}/decline", HandleAsync).RequirePermission(ChatPermissions.Call).WithName("Chat_DeclineCallGuest");

    private static async Task<Results<Ok<CallGuestDto>, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new AnswerCallGuestCommand(id, false), ct)).ToOkResult();
}

/// <summary>DELETE /external/call-guests/{id}: take a colleague out of the call, or withdraw a proposal that is still waiting.</summary>
public sealed class RemoveCallGuest : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapDelete("/call-guests/{id:int}", HandleAsync).RequirePermission(ChatPermissions.Call).WithName("Chat_RemoveCallGuest");

    private static async Task<Results<Ok<CallGuestDto>, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RemoveCallGuestCommand(id), ct)).ToOkResult();
}

/// <summary>GET /external/call-invitations: the calls with another organisation this person was added to and may join.</summary>
public sealed class ListCallInvitations : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapGet("/call-invitations", HandleAsync).RequirePermission(ChatPermissions.Call).WithName("Chat_ListCallInvitations");

    private static async Task<Results<Ok<IReadOnlyList<CallInvitationDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListCallInvitationsQuery(), ct)).ToOkResult();
}
