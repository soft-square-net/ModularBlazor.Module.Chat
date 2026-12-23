using soft.square.net.WebApi.Modules.Chat.UseCases.Moderation;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

namespace soft.square.net.WebApi.Modules.Chat.Web.Moderation;

public sealed record ReportRequest(string Reason, string? Note);

/// <summary>POST /conversations/{id}/messages/{seq}/report: a member reports another member's message to the moderators.</summary>
public sealed class ReportMessage : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapPost("/{id:int}/messages/{seq:long}/report", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_ReportMessage");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(int id, long seq, ReportRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ReportMessageCommand(id, seq, request.Reason, request.Note), ct)).ToNoContentResult();
}

/// <summary>GET /moderation/reports?status=open: the reports (permission chat.audit).</summary>
public sealed class ListReports : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder moderation) =>
        moderation.MapGet("/reports", HandleAsync).RequirePermission(ChatPermissions.Audit).WithName("Chat_ListReports");

    private static async Task<Results<Ok<IReadOnlyList<ReportDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? status = null, int take = 50) =>
        (await sender.Send(new ListReportsQuery(status, take), ct)).ToOkResult();
}

public sealed record ResolveRequest(string Action, string? Note);

/// <summary>POST /moderation/reports/{id}/resolve: dismiss, or remove the message (refused under a legal hold). Audited.</summary>
public sealed class ResolveReport : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder moderation) =>
        moderation.MapPost("/reports/{id:int}/resolve", HandleAsync).RequirePermission(ChatPermissions.Audit).WithName("Chat_ResolveReport");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(int id, ResolveRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ResolveReportCommand(id, request.Action, request.Note), ct)).ToNoContentResult();
}

public sealed record ContextRequest(string Reason);

/// <summary>POST /moderation/reports/{id}/context: the messages around the reported one, with a stated reason; audited.</summary>
public sealed class ReadContext : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder moderation) =>
        moderation.MapPost("/reports/{id:int}/context", HandleAsync).RequirePermission(ChatPermissions.Audit).WithName("Chat_ReadReportContext");

    private static async Task<Results<Ok<IReadOnlyList<MessageDto>>, ProblemHttpResult>> HandleAsync(int id, ContextRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ReadContextCommand(id, request.Reason), ct)).ToOkResult();
}

/// <summary>GET /moderation/holds: every legal hold, newest first.</summary>
public sealed class ListHolds : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder moderation) =>
        moderation.MapGet("/holds", HandleAsync).RequirePermission(ChatPermissions.Audit).WithName("Chat_ListHolds");

    private static async Task<Results<Ok<IReadOnlyList<HoldDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListHoldsQuery(), ct)).ToOkResult();
}

public sealed record HoldRequest(string Scope, string Target, string Reason);

/// <summary>POST /moderation/holds: freezes a user's messages or a conversation, with a reason.</summary>
public sealed class CreateHold : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder moderation) =>
        moderation.MapPost("/holds", HandleAsync).RequirePermission(ChatPermissions.Audit).WithName("Chat_CreateHold");

    private static async Task<Results<Created<int>, ProblemHttpResult>> HandleAsync(HoldRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CreateHoldCommand(request.Scope, request.Target, request.Reason), ct)).ToCreatedResult(id => $"/api/chat/moderation/holds");
}

/// <summary>POST /moderation/holds/{id}/release.</summary>
public sealed class ReleaseHold : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder moderation) =>
        moderation.MapPost("/holds/{id:int}/release", HandleAsync).RequirePermission(ChatPermissions.Audit).WithName("Chat_ReleaseHold");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ReleaseHoldCommand(id), ct)).ToNoContentResult();
}

public sealed record ExportHeldRequest(string Reason);

/// <summary>POST /moderation/holds/{id}/export: the whole conversation under an active hold, for the legal team, with a stated reason. Audited.</summary>
public sealed class ExportHeldChat : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder moderation) =>
        moderation.MapPost("/holds/{id:int}/export", HandleAsync).RequirePermission(ChatPermissions.Audit).WithName("Chat_ExportHeldChat");

    private static async Task<Results<Ok<HeldChatExportDto>, ProblemHttpResult>> HandleAsync(int id, ExportHeldRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ExportHeldChatCommand(id, request.Reason), ct)).ToOkResult();
}

/// <summary>GET /moderation/audit: who read, removed, held or erased what, and why.</summary>
public sealed class ListAudit : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder moderation) =>
        moderation.MapGet("/audit", HandleAsync).RequirePermission(ChatPermissions.Audit).WithName("Chat_ListAudit");

    private static async Task<Results<Ok<IReadOnlyList<AuditDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, int take = 100) =>
        (await sender.Send(new ListAuditQuery(take), ct)).ToOkResult();
}

/// <summary>GET /me/export: the caller's own messages as data.</summary>
public sealed class ExportMyData : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder me) =>
        me.MapGet("/export", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_ExportMyData");

    private static async Task<Results<Ok<ExportDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ExportMyDataQuery(), ct)).ToOkResult();
}

/// <summary>GET /me/reports: the reports the caller made and what became of them.</summary>
public sealed class ListMyReports : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder me) =>
        me.MapGet("/reports", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_ListMyReports");

    private static async Task<Results<Ok<IReadOnlyList<MyReportDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, int take = 50) =>
        (await sender.Send(new ListMyReportsQuery(take), ct)).ToOkResult();
}

/// <summary>POST /me/erase: erases the caller's messages (tombstones); chats under a legal hold wait until it is released.</summary>
public sealed class EraseMyMessages : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder me) =>
        me.MapPost("/erase", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_EraseMyMessages");

    private static async Task<Results<Ok<EraseResultDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new EraseMyMessagesCommand(), ct)).ToOkResult();
}
