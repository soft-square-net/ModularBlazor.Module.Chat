using Carter;
using Chats = soft.square.net.WebApi.Modules.Chat.Web.Conversations;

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

        var people = app.MapGroup("/people").WithTags("People").AddEndpointFilter<ChatProblemsFilter>();
        Chats.FindPeople.Map(people);

        var search = app.MapGroup("/search").WithTags("Search").AddEndpointFilter<ChatProblemsFilter>();
        Chats.SearchMessages.Map(search);
    }
}
