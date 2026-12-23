using Carter;
using Chats = soft.square.net.WebApi.Modules.Chat.Web.Conversations;
using Moderations = soft.square.net.WebApi.Modules.Chat.Web.Moderation;
using Calls = soft.square.net.WebApi.Modules.Chat.Web.Calls;
using Activities = soft.square.net.WebApi.Modules.Chat.Web.Activity;
using Externals = soft.square.net.WebApi.Modules.Chat.Web.External;
using Encrypt = soft.square.net.WebApi.Modules.Chat.Web.Encryption;

namespace soft.square.net.WebApi.Modules.Chat.Web;

/// <summary>
/// The module's route table, and its only Carter module (the runtime maps the Carter modules of the entry assembly,
/// under <c>/api/chat</c>). Every endpoint is listed here once, in the order of the OpenAPI document. A new
/// endpoint: add its class under the resource folder, then one line here.
/// </summary>
public sealed class ChatRoutes : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app)
    {
        // Problem details for domain rules and lost races, on the module's own groups (module code, unloads with it).
        var chats = app.MapGroup("/conversations").WithTags("Conversations").AddEndpointFilter<ChatProblemsFilter>();
        Chats.List.Map(chats);
        Chats.StartDirect.Map(chats);
        Chats.CreateGroup.Map(chats);
        Chats.ListChannels.Map(chats);
        Chats.CreateChannel.Map(chats);
        Chats.JoinChannel.Map(chats);
        Chats.Leave.Map(chats);
        Chats.AddMembers.Map(chats);
        Chats.GetMessages.Map(chats);
        Chats.SendMessage.Map(chats);
        Chats.EditMessage.Map(chats);
        Chats.DeleteMessage.Map(chats);
        Chats.MarkRead.Map(chats);
        Activities.Typing.Map(chats);

        var people = app.MapGroup("/people").WithTags("People").AddEndpointFilter<ChatProblemsFilter>();
        Chats.FindPeople.Map(people);

        var external = app.MapGroup("/external").WithTags("External").AddEndpointFilter<ChatProblemsFilter>();
        Externals.GetPolicy.Map(external);
        Externals.SetPolicy.Map(external);
        Externals.GetProfile.Map(external);
        Externals.SetProfile.Map(external);
        Externals.ListInvitations.Map(external);
        Externals.SendInvitation.Map(external);
        Externals.AcceptInvitation.Map(external);
        Externals.DeclineInvitation.Map(external);
        Externals.BlockInvitation.Map(external);
        Externals.AddCallGuests.Map(external);
        Externals.ListCallGuests.Map(external);
        Externals.AcceptCallGuest.Map(external);
        Externals.DeclineCallGuest.Map(external);
        Externals.RemoveCallGuest.Map(external);
        Externals.ListCallInvitations.Map(external);

        var encryption = app.MapGroup("/encryption").WithTags("Encryption").AddEndpointFilter<ChatProblemsFilter>();
        Encrypt.GetEncryption.Map(encryption);
        Encrypt.EnableEncryption.Map(encryption);
        Encrypt.RotateEncryption.Map(encryption);

        var activity = app.MapGroup("/activity").WithTags("Activity").AddEndpointFilter<ChatProblemsFilter>();
        Activities.GetBadge.Map(activity);
        Activities.ListNotices.Map(activity);
        Activities.Heartbeat.Map(activity);
        Activities.GetPresence.Map(activity);

        Moderations.ReportMessage.Map(chats);
        var moderation = app.MapGroup("/moderation").WithTags("Moderation").AddEndpointFilter<ChatProblemsFilter>();
        Moderations.ListReports.Map(moderation);
        Moderations.ResolveReport.Map(moderation);
        Moderations.ReadContext.Map(moderation);
        Moderations.ListHolds.Map(moderation);
        Moderations.CreateHold.Map(moderation);
        Moderations.ReleaseHold.Map(moderation);
        Moderations.ExportHeldChat.Map(moderation);
        Moderations.ListAudit.Map(moderation);
        var mine = app.MapGroup("/me").WithTags("MyData").AddEndpointFilter<ChatProblemsFilter>();
        Moderations.ExportMyData.Map(mine);
        Moderations.ListMyReports.Map(mine);
        Moderations.EraseMyMessages.Map(mine);

        var calls = app.MapGroup("/calls").WithTags("Calls").AddEndpointFilter<ChatProblemsFilter>();
        Calls.GetIce.Map(calls);
        Calls.Signal.Map(calls);
        Calls.GetCallConfig.Map(calls);
        Calls.JoinRoom.Map(calls);
        Calls.JoinGuestRoom.Map(calls);
        Calls.ListCalls.Map(calls);
        Calls.CallWebhook.Map(calls);

        var system = app.MapGroup("/system").WithTags("System").AddEndpointFilter<ChatProblemsFilter>();
        Activities.PostSystemMessage.Map(system);

        var search = app.MapGroup("/search").WithTags("Search").AddEndpointFilter<ChatProblemsFilter>();
        Chats.SearchMessages.Map(search);
    }
}
