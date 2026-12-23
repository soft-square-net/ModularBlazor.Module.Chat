using soft.square.net.WebApi.Modules.Chat.UseCases.Encryption;

namespace soft.square.net.WebApi.Modules.Chat.Web.Encryption;

/// <summary>GET /encryption: whether the tenant's chats are encrypted at rest and how far the older ones are (administrators).</summary>
public sealed class GetEncryption : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder encryption) =>
        encryption.MapGet("/", HandleAsync).RequirePermission(ChatPermissions.Manage).WithName("Chat_GetEncryption");

    private static async Task<Results<Ok<EncryptionDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetEncryptionQuery(), ct)).ToOkResult();
}

/// <summary>POST /encryption/enable: encrypt the tenant's chats at rest, for good (new messages at once, older ones in the background).</summary>
public sealed class EnableEncryption : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder encryption) =>
        encryption.MapPost("/enable", HandleAsync).RequirePermission(ChatPermissions.Manage).WithName("Chat_EnableEncryption");

    private static async Task<Results<Ok<EncryptionDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new EnableEncryptionCommand(), ct)).ToOkResult();
}

/// <summary>POST /encryption/rotate: make a new data key; new values use it and the background job seals the older ones again.</summary>
public sealed class RotateEncryption : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder encryption) =>
        encryption.MapPost("/rotate", HandleAsync).RequirePermission(ChatPermissions.Manage).WithName("Chat_RotateEncryption");

    private static async Task<Results<Ok<EncryptionDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new RotateEncryptionCommand(), ct)).ToOkResult();
}
