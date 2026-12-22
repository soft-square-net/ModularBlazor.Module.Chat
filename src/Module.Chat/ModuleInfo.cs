using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Shell;
using soft.square.net.Module.Chat.Pages;

// Default settings of this client module: read by the WebApi's client-modules core module when the file is uploaded.
// Open to every signed-in user: what each one may do is decided by the API (chat.* permissions in the user's
// tenant), and the page shows its answer. The API is tenant-bound, so sign in to a tenant to use it.
[assembly: ClientModule(Name = "Chat", Layout = "default", RoutePrefixes = new[] { "chat" },
    Dependencies = new[] { "WebApi.Modules.Chat.Client" }, Styles = new[] { "chat.css" }, Scripts = new[] { "call.js" },
    NavTitle = "Chat", NavHref = "chat", NavOrder = 50)]

// The dock panel in the layout's footer: its tab shows the badge (chats with unread messages plus invitations waiting)
// before the module is downloaded; the panel loads when it is first opened.
[assembly: Dock("chat", "Chat", typeof(ChatDock), Icon = "messages-square", Badge = "api/chat/activity/badge", BadgeRefresh = 30, Order = 50,
    Permissions = new[] { "chat.read" })]
