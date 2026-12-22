using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

namespace soft.square.net.WebApi.Modules.Chat.Web.Conversations;

/// <summary>GET /conversations: the caller's chats, most recently active first, with their unread counts.</summary>
public sealed class List : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapGet("/", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_ListConversations");

    private static async Task<Results<Ok<IReadOnlyList<ConversationDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListConversationsQuery(), ct)).ToOkResult();
}

/// <summary>POST /conversations/direct: the direct chat with a member of the tenant (the existing one, or a new one).</summary>
public sealed class StartDirect : IEndpoint
{
    /// <summary>The request body.</summary>
    public sealed record NewDirect(string UserId);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapPost("/direct", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_StartDirect");

    private static async Task<Results<Ok<StartedConversation>, ProblemHttpResult>> HandleAsync(NewDirect request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new StartDirectCommand(request.UserId), ct)).ToOkResult();
}

/// <summary>POST /conversations: a private group of tenant members; 201 with the group.</summary>
public sealed class CreateGroup : IEndpoint
{
    /// <summary>The request body.</summary>
    public sealed record NewGroup(string Title, IReadOnlyList<string> MemberIds);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapPost("/", HandleAsync).RequirePermission(ChatPermissions.Manage).WithName("Chat_CreateGroup");

    private static async Task<Results<Created<ConversationDto>, ProblemHttpResult>> HandleAsync(NewGroup request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CreateGroupCommand(request.Title, request.MemberIds), ct)).ToCreatedResult(c => $"conversations/{c.Id}");
}

/// <summary>GET /conversations/{id}/messages: the newest messages (oldest first), or with afterSeq the ones missed, or with beforeSeq older ones.</summary>
public sealed class GetMessages : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapGet("/{id:int}/messages", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_GetMessages");

    private static async Task<Results<Ok<MessagePage>, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct,
        long? afterSeq = null, long? beforeSeq = null, int take = 50) =>
        (await sender.Send(new GetMessagesQuery(id, afterSeq, beforeSeq, take), ct)).ToOkResult();
}

/// <summary>POST /conversations/{id}/messages: write a message; 201 with it.</summary>
public sealed class SendMessage : IEndpoint
{
    /// <summary>The request body.</summary>
    public sealed record NewMessage(string Text, IReadOnlyList<string>? MentionIds = null, IReadOnlyList<MessageAttachment>? Attachments = null);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapPost("/{id:int}/messages", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_SendMessage");

    private static async Task<Results<Created<MessageDto>, ProblemHttpResult>> HandleAsync(int id, NewMessage request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new SendMessageCommand(id, request.Text, request.MentionIds, request.Attachments), ct)).ToCreatedResult(m => $"conversations/{id}/messages/{m.Seq}");
}

/// <summary>POST /conversations/{id}/read: the caller has read up to a message number; answers the stored position.</summary>
public sealed class MarkRead : IEndpoint
{
    /// <summary>The request body.</summary>
    public sealed record ReadUpTo(long Seq);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapPost("/{id:int}/read", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_MarkRead");

    private static async Task<Results<Ok<long>, ProblemHttpResult>> HandleAsync(int id, ReadUpTo request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new MarkReadCommand(id, request.Seq), ct)).ToOkResult();
}

/// <summary>GET /people?q=: members of the caller's tenant by name, to start a chat with.</summary>
public sealed class FindPeople : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder people) =>
        people.MapGet("/", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_FindPeople");

    private static async Task<Results<Ok<IReadOnlyList<PersonDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? q = null, int take = 20) =>
        (await sender.Send(new FindPeopleQuery(q, take), ct)).ToOkResult();
}

/// <summary>GET /conversations/channels?q=: the tenant's open channels, to join.</summary>
public sealed class ListChannels : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapGet("/channels", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_ListChannels");

    private static async Task<Results<Ok<IReadOnlyList<ChannelDto>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? q = null) =>
        (await sender.Send(new ListChannelsQuery(q), ct)).ToOkResult();
}

/// <summary>POST /conversations/channels: an open channel the caller owns; 201.</summary>
public sealed class CreateChannel : IEndpoint
{
    /// <summary>The request body.</summary>
    public sealed record NewChannel(string Title);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapPost("/channels", HandleAsync).RequirePermission(ChatPermissions.Manage).WithName("Chat_CreateChannel");

    private static async Task<Results<Created<ConversationDto>, ProblemHttpResult>> HandleAsync(NewChannel request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CreateChannelCommand(request.Title), ct)).ToCreatedResult(c => $"conversations/{c.Id}");
}

/// <summary>POST /conversations/{id}/join: join an open channel.</summary>
public sealed class JoinChannel : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapPost("/{id:int}/join", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_JoinChannel");

    private static async Task<Results<Ok<ConversationDto>, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new JoinChannelCommand(id), ct)).ToOkResult();
}

/// <summary>POST /conversations/{id}/leave: leave a group or channel.</summary>
public sealed class Leave : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapPost("/{id:int}/leave", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_Leave");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new LeaveCommand(id), ct)).ToNoContentResult();
}

/// <summary>POST /conversations/{id}/members: the owner adds members of the tenant.</summary>
public sealed class AddMembers : IEndpoint
{
    /// <summary>The request body.</summary>
    public sealed record NewMembers(IReadOnlyList<string> UserIds);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapPost("/{id:int}/members", HandleAsync).RequirePermission(ChatPermissions.Manage).WithName("Chat_AddMembers");

    private static async Task<Results<Ok<ConversationDto>, ProblemHttpResult>> HandleAsync(int id, NewMembers request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new AddMembersCommand(id, request.UserIds), ct)).ToOkResult();
}

/// <summary>PUT /conversations/{id}/messages/{seq}: edit your own message within the edit window (409 after it).</summary>
public sealed class EditMessage : IEndpoint
{
    /// <summary>The request body.</summary>
    public sealed record MessageEdit(string Text, IReadOnlyList<string>? MentionIds = null);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapPut("/{id:int}/messages/{seq:long}", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_EditMessage");

    private static async Task<Results<Ok<MessageDto>, ProblemHttpResult>> HandleAsync(int id, long seq, MessageEdit request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new EditMessageCommand(id, seq, request.Text, request.MentionIds), ct)).ToOkResult();
}

/// <summary>DELETE /conversations/{id}/messages/{seq}: the sender or the owner removes a message (a tombstone stays).</summary>
public sealed class DeleteMessage : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder chats) =>
        chats.MapDelete("/{id:int}/messages/{seq:long}", HandleAsync).RequirePermission(ChatPermissions.Send).WithName("Chat_DeleteMessage");

    private static async Task<Results<Ok<MessageDto>, ProblemHttpResult>> HandleAsync(int id, long seq, ISender sender, CancellationToken ct) =>
        (await sender.Send(new DeleteMessageCommand(id, seq), ct)).ToOkResult();
}

/// <summary>GET /search?q=: messages of the caller's own conversations containing the text (Arabic-folded).</summary>
public sealed class SearchMessages : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder search) =>
        search.MapGet("/", HandleAsync).RequirePermission(ChatPermissions.Read).WithName("Chat_SearchMessages");

    private static async Task<Results<Ok<IReadOnlyList<MessageHit>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? q = null, int take = 30) =>
        (await sender.Send(new SearchMessagesQuery(q, take), ct)).ToOkResult();
}
