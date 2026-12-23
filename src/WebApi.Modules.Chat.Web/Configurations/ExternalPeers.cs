using Ardalis.Result;
using Mediator;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.UseCases.Calls;
using soft.square.net.WebApi.Modules.Chat.UseCases.External;

namespace soft.square.net.WebApi.Modules.Chat.Web.Configurations;

/// <summary>
/// Reaches another tenant by running the command in that tenant's scope of the module's own provider (its database, its
/// settings, its policy), the way the module's background jobs do. The command carries the calling tenant's id from the
/// server, never from a client. Takes <see cref="ILoggerFactory"/>, not <c>ILogger&lt;T&gt;</c>, so the host caches no module type.
/// </summary>
internal sealed class TenantScopedPeers(IServiceProvider services, ITenantDirectory tenants, ILoggerFactory loggers) : IExternalPeers
{
    private readonly ILogger _log = loggers.CreateLogger("soft.square.net.WebApi.Modules.Chat.Peers");

    public IReadOnlyList<string> OtherTenantIds(string myTenantId) =>
        [.. tenants.All.Where(t => t.IsActive && !string.Equals(t.Id, myTenantId, StringComparison.OrdinalIgnoreCase)).Select(t => t.Id)];

    public async Task<Result<T>> SendAsync<T>(string tenantId, ICommand<Result<T>> command, CancellationToken ct)
    {
        if (tenants.Find(tenantId) is not { IsActive: true } tenant) return Result<T>.NotFound("That organisation is not available.");
        try
        {
            await using var scope = services.CreateTenantScope(tenant);
            return await scope.ServiceProvider.GetRequiredService<ISender>().Send(command, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.LogWarning(e, "A chat command for tenant {Tenant} failed.", tenantId);
            return Result<T>.Unavailable("That organisation could not be reached.");
        }
    }
}

/// <summary>
/// Every minute, sends the messages of external chats that could not be delivered when they were written (the other tenant
/// was down or had chats switched off), in every active tenant. Safe on every replica: a delivery is by message id, so a repeat changes nothing.
/// </summary>
internal sealed class ExternalOutbox(IServiceProvider services, ITenantDirectory tenants, TimeProvider clock, ILoggerFactory loggers) : BackgroundService
{
    private readonly ILogger _log = loggers.CreateLogger("soft.square.net.WebApi.Modules.Chat.Outbox");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromMinutes(1), clock, stoppingToken);
                foreach (var tenant in tenants.All.Where(t => t.IsActive))
                {
                    try
                    {
                        await using var scope = services.CreateTenantScope(tenant);
                        var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new PushPendingExternalCommand(), stoppingToken);
                        if (result.IsSuccess && result.Value > 0) _log.LogInformation("Chat outbox of {Tenant}: {Count} messages delivered.", tenant.Id, result.Value);
                        var calls = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new RetryPairCallHandoversCommand(), stoppingToken);
                        if (calls.IsSuccess && calls.Value > 0) _log.LogInformation("Chat outbox of {Tenant}: {Count} finished calls handed over.", tenant.Id, calls.Value);
                    }
                    catch (Exception e) when (e is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                    {
                        _log.LogWarning(e, "Chat outbox of {Tenant} failed; it runs again in a minute.", tenant.Id);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
