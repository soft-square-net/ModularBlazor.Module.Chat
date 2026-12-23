using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using soft.square.net.WebApi.Modules.Chat.Infrastructure;
using soft.square.net.WebApi.Modules.Chat.UseCases.Activity;
using soft.square.net.WebApi.Modules.Chat.UseCases.Calls;
using soft.square.net.WebApi.Modules.Chat.UseCases.Moderation;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;

namespace soft.square.net.WebApi.Modules.Chat.Web.Configurations;

public static class ServiceConfigs
{
    /// <summary>
    /// Everything the module registers, in the module's own container (never the host's): settings, data access, any
    /// services the use cases share, and the mediator with every handler.
    /// </summary>
    public static IServiceCollection AddServiceConfigs(this IServiceCollection services, IConfiguration settings)
    {
        services.Configure<ChatOptions>(settings.GetSection("Chat"));
        services.AddInfrastructureServices();
        services.AddScoped<ChatNames>();
        services.AddScoped<ChatLive>();
        services.AddScoped<HoldGuard>();
        services.AddScoped<AuditWriter>();
        services.AddScoped<MessageEraser>();
        services.AddHostedService<ChatRetention>();
        services.AddHostedService<ChatEncryptionBackfill>();
        services.AddSingleton<PresenceTracker>();
        services.AddHostedService<ChatNotifier>();
        services.AddSingleton<IExternalPeers, TenantScopedPeers>();
        services.AddScoped<ExternalSync>();
        services.AddSingleton<ExternalRingThrottle>();
        services.AddHostedService<ExternalOutbox>();

        // Services shared by several use cases go here (AddScoped<...>()); handlers themselves need no registration.

        services.AddMediatorSourceGen();
        return services;
    }
}
