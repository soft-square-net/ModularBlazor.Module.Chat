namespace soft.square.net.WebApi.Modules.Chat.UseCases;

/// <summary>
/// The module's permissions, named <c>&lt;module&gt;.&lt;action&gt;</c>. Declare every permission the module uses (the
/// manifest lists <see cref="All"/>); activation fails on an undeclared one. Admins grant them per tenant. Nobody reads
/// or writes chat while acting as another user (<see cref="PermissionDefinition.BlockedWhileActing"/>).
/// </summary>
public static class ChatPermissions
{
    public const string Read = "chat.read";
    public const string Send = "chat.send";
    public const string Manage = "chat.manage";
    public const string System = "chat.system";
    public const string Call = "chat.call";
    public const string Audit = "chat.audit";

    public static IReadOnlyList<PermissionDefinition> All { get; } =
    [
        new(Read, "Read your conversations and find people to chat with.") { BlockedWhileActing = true },
        new(Send, "Start chats and write messages.") { BlockedWhileActing = true },
        new(Manage, "Create groups.") { BlockedWhileActing = true },
        new(System, "Write system messages into channels and groups (for workflows and services).") { BlockedWhileActing = true },
        new(Call, "Place and answer audio and video calls in direct chats.") { BlockedWhileActing = true },
        new(Audit, "Moderate: see reports, remove reported messages, place legal holds, read the audit log (every read is audited).") { BlockedWhileActing = true }
    ];
}
