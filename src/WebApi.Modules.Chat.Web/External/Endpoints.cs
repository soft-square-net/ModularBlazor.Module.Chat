using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;

namespace soft.square.net.WebApi.Modules.Chat.Web.External;

/// <summary>GET /external/policy: the tenant's rule for chats with other tenants (administrators).</summary>
public sealed class GetPolicy : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapGet("/policy", HandleAsync).RequirePermission(ChatPermissions.Manage).WithName("Chat_GetExternalPolicy");

    private static async Task<Results<Ok<ExternalPolicyDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetExternalPolicyQuery(), ct)).ToOkResult();
}

/// <summary>PUT /external/policy: switch chats with other tenants on or off (off by default), open or by an allow or deny list of tenants.</summary>
public sealed class SetPolicy : IEndpoint
{
    /// <summary>The request body. <c>Mode</c>: open, allowlist or denylist.</summary>
    public sealed record PolicyBody(bool Enabled, string Mode, IReadOnlyList<string>? Tenants = null, bool AllowCalls = false, bool AllowGroupCalls = false);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapPut("/policy", HandleAsync).RequirePermission(ChatPermissions.Manage).WithName("Chat_SetExternalPolicy");

    private static async Task<Results<Ok<ExternalPolicyDto>, ProblemHttpResult>> HandleAsync(PolicyBody request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new SetExternalPolicyCommand(request.Enabled, request.Mode, request.Tenants, request.AllowCalls, request.AllowGroupCalls), ct)).ToOkResult();
}

/// <summary>GET /external/me: the caller's handle and whether others can find them.</summary>
public sealed class GetProfile : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapGet("/me", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_GetChatProfile");

    private static async Task<Results<Ok<ChatProfileDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetChatProfileQuery(), ct)).ToOkResult();
}

/// <summary>PUT /external/me: choose a handle and whether to be found by it (needs the tenant's policy on; the handle is unique across tenants).</summary>
public sealed class SetProfile : IEndpoint
{
    /// <summary>The request body.</summary>
    public sealed record ProfileBody(string? Handle, bool Discoverable);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapPut("/me", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_SetChatProfile");

    private static async Task<Results<Ok<ChatProfileDto>, ProblemHttpResult>> HandleAsync(ProfileBody request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new SetChatProfileCommand(request.Handle, request.Discoverable), ct)).ToOkResult();
}

/// <summary>GET /external/invitations: open invitations to the caller, and the ones they sent that are still pending.</summary>
public sealed class ListInvitations : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapGet("/invitations", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_ListInvitations");

    private static async Task<Results<Ok<IReadOnlyList<InvitationDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListInvitationsQuery(), ct)).ToOkResult();
}

/// <summary>
/// POST /external/invitations: ask to chat with the person who chose this handle in another tenant. Always answers 202 with the
/// same text, whether or not anyone could be reached.
/// </summary>
public sealed class SendInvitation : IEndpoint
{
    /// <summary>The request body: the handle, and a short note (200 characters, no links).</summary>
    public sealed record InvitationBody(string Handle, string? Note = null);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapPost("/invitations", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_SendInvitation");

    private static async Task<Results<Accepted<InvitationSent>, ProblemHttpResult>> HandleAsync(InvitationBody request, ISender sender, CancellationToken ct)
    {
        var result = await sender.Send(new SendInvitationCommand(request.Handle, request.Note), ct);
        return result.IsSuccess ? TypedResults.Accepted((string?)null, result.Value) : result.ToProblem();
    }
}

/// <summary>POST /external/invitations/{id}/accept: start the chat; answers the new conversation.</summary>
public sealed class AcceptInvitation : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapPost("/invitations/{id:int}/accept", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_AcceptInvitation");

    private static async Task<Results<Ok<ConversationDto>, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct)
    {
        var result = await sender.Send(new AnswerInvitationCommand(id, "accept"), ct);
        return result.IsSuccess ? TypedResults.Ok(result.Value!) : result.ToProblem();
    }
}

/// <summary>POST /external/invitations/{id}/decline: say no. The inviter is never told.</summary>
public sealed class DeclineInvitation : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapPost("/invitations/{id:int}/decline", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_DeclineInvitation");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct)
    {
        var result = await sender.Send(new AnswerInvitationCommand(id, "decline"), ct);
        return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
    }
}

/// <summary>POST /external/invitations/{id}/block: say no, and never receive one from this person again (silently refused).</summary>
public sealed class BlockInvitation : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder external) =>
        external.MapPost("/invitations/{id:int}/block", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_BlockInvitation");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct)
    {
        var result = await sender.Send(new AnswerInvitationCommand(id, "block"), ct);
        return result.IsSuccess ? TypedResults.NoContent() : result.ToProblem();
    }
}
