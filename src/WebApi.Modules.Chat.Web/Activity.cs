using soft.square.net.WebApi.Modules.Chat.UseCases.Activity;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

namespace soft.square.net.WebApi.Modules.Chat.Web.Activity;

/// <summary>POST /conversations/{id}/typing: "I am typing" to the other members of the chat. Nothing is stored.</summary>
public sealed class Typing : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapPost("/{id:int}/typing", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_Typing");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new TypingCommand(id), ct)).ToNoContentResult();
}

/// <summary>GET /activity/badge: the chats with unread messages and the invitations waiting, for the shell's badge (<c>count</c> is the sum).</summary>
public sealed class GetBadge : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder activity) =>
        activity.MapGet("/badge", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_GetBadge");

    private static async Task<Results<Ok<BadgeDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetBadgeQuery(), ct)).ToOkResult();
}

/// <summary>GET /activity/notices: the caller's notices (chats left unread for a while).</summary>
public sealed class ListNotices : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder activity) =>
        activity.MapGet("/notices", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_ListNotices");

    private static async Task<Results<Ok<IReadOnlyList<NoticeDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListNoticesQuery(), ct)).ToOkResult();
}

/// <summary>POST /activity/heartbeat: "I am here", every 30 seconds while the page is open.</summary>
public sealed class Heartbeat : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder activity) =>
        activity.MapPost("/heartbeat", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_Heartbeat");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new HeartbeatCommand(), ct)).ToNoContentResult();
}

/// <summary>GET /activity/presence: the ids of the people the caller shares a chat with who are online (best effort, see the README).</summary>
public sealed class GetPresence : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder activity) =>
        activity.MapGet("/presence", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_GetPresence");

    private static async Task<Results<Ok<IReadOnlyList<string>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetPresenceQuery(), ct)).ToOkResult();
}

/// <summary>POST /system/messages: a message from the system into a channel or group, for workflows (needs <c>chat.system</c>).</summary>
public sealed class PostSystemMessage : IEndpoint
{
    /// <summary>The request body: the channel's id or exact title, and the text.</summary>
    public sealed record SystemMessageBody(string Channel, string Text);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder system) =>
        system.MapPost("/messages", HandleAsync).RequirePermission(ChatPermissions.System).WithName("Chat_PostSystemMessage");

    private static async Task<Results<Created<MessageDto>, ProblemHttpResult>> HandleAsync(SystemMessageBody request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new PostSystemMessageCommand(request.Channel, request.Text), ct)).ToCreatedResult(m => $"/api/chat/conversations/{m.ConversationId}/messages?after={m.Seq - 1}");
}
