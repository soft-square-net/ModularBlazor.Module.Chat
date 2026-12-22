using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts;
using soft.square.net.WebApi.Modules.Chat.Web.Configurations;

namespace soft.square.net.WebApi.Modules.Chat.Web;

/// <summary>
/// The module: its manifest (id, name, version, route prefix, default settings, permissions) and its services.
/// This is the composition root (the Ardalis template's Program.cs): the runtime creates it, reads the manifest and
/// calls <see cref="ConfigureServices"/> on the module's own container; the endpoints are in
/// <see cref="ChatRoutes"/>, mapped under <c>/api/chat</c>. Tenant data, schema "chat".
/// </summary>
public sealed class ChatModule : IRuntimeModule
{
    public ModuleManifest Manifest { get; } = new("chat", "Chat", "0.1.0", "chat")
    {
        Description = "Chat between the users of a tenant (and, later, with users of other tenants), in Arabic and English. T0: scaffold from the template; the example Notes feature is replaced in T1.",
        DefaultSettings = new Dictionary<string, string?> { ["Chat:MaxPageSize"] = "100" },
        Permissions = ChatPermissions.All
    };

    public void ConfigureServices(IServiceCollection services, IConfiguration settings) => services.AddServiceConfigs(settings);
}
