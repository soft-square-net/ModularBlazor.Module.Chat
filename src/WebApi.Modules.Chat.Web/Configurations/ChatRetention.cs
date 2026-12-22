using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;

namespace soft.square.net.WebApi.Modules.Chat.Web.Configurations;

/// <summary>
/// Applies <see cref="ChatOptions.RetentionDays"/> to every active tenant every <see cref="ChatOptions.RetentionInterval"/>
/// (a minute after the module loads), in a tenant scope of the module's own provider. Off while the setting is 0.
/// Safe on every replica: a second run finds nothing left. Takes <see cref="ILoggerFactory"/>, like Storage's sweeper.
/// </summary>
internal sealed class ChatRetention(IServiceProvider services, ITenantDirectory tenants, IOptions<ChatOptions> options, TimeProvider clock,
    ILoggerFactory loggers) : BackgroundService
{
    private readonly ILogger _log = loggers.CreateLogger("soft.square.net.WebApi.Modules.Chat.Retention");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.RetentionInterval;
        if (interval <= TimeSpan.Zero) return;
        var wait = interval < TimeSpan.FromMinutes(1) ? interval : TimeSpan.FromMinutes(1);
        try
        {
            while (true)
            {
                await Task.Delay(wait, clock, stoppingToken);
                if (options.Value.RetentionDays > 0) await PurgeAllAsync(stoppingToken);
                await EraseAllAsync(stoppingToken);
                wait = interval;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    /// <summary>Finishes the erase requests that waited for a legal hold (every tenant, every pass).</summary>
    private async Task EraseAllAsync(CancellationToken ct)
    {
        foreach (var tenant in tenants.All.Where(t => t.IsActive))
        {
            try
            {
                await using var scope = services.CreateTenantScope(tenant);
                var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new UseCases.Moderation.RunPendingErasuresCommand(), ct);
                if (result.IsSuccess && result.Value > 0) _log.LogInformation("Chat erasure in {Tenant}: {Count} waiting requests completed.", tenant.Id, result.Value);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _log.LogWarning(e, "Chat erasure of {Tenant} failed; it runs again in {Interval}.", tenant.Id, options.Value.RetentionInterval);
            }
        }
    }

    private async Task PurgeAllAsync(CancellationToken ct)
    {
        foreach (var tenant in tenants.All.Where(t => t.IsActive))
        {
            try
            {
                var total = 0;
                int done;
                do
                {
                    await using var scope = services.CreateTenantScope(tenant);
                    var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new PurgeOldMessagesCommand(), ct);
                    done = result.IsSuccess ? result.Value : 0;
                    total += done;
                } while (done >= 500 && !ct.IsCancellationRequested);
                if (total > 0) _log.LogInformation("Chat retention in {Tenant}: {Count} messages removed.", tenant.Id, total);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _log.LogWarning(e, "Chat retention of {Tenant} failed; it runs again in {Interval}.", tenant.Id, options.Value.RetentionInterval);
            }
        }
    }
}
