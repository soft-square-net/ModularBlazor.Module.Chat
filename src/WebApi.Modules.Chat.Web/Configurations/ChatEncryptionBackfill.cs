using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.UseCases.Encryption;

namespace soft.square.net.WebApi.Modules.Chat.Web.Configurations;

/// <summary>
/// Seals the messages (then the previews and report copies) that were written before a tenant switched encryption on.
/// Every minute, in each active tenant, a batch at a time until nothing is left; tenants that never switched it on cost one
/// cheap query. Safe on every replica: a second run finds less or nothing.
/// </summary>
internal sealed class ChatEncryptionBackfill(IServiceProvider services, ITenantDirectory tenants, TimeProvider clock, ILoggerFactory loggers) : BackgroundService
{
    private readonly ILogger _log = loggers.CreateLogger("soft.square.net.WebApi.Modules.Chat.Encryption");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromMinutes(1), clock, stoppingToken);
                foreach (var tenant in tenants.All.Where(t => t.IsActive)) await SealAsync(tenant, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task SealAsync(TenantInfo tenant, CancellationToken ct)
    {
        try
        {
            var total = 0;
            int done;
            do
            {
                await using var scope = services.CreateTenantScope(tenant);
                var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new EncryptExistingCommand(), ct);
                done = result.IsSuccess ? result.Value : 0;
                total += done;
            } while (done > 0 && !ct.IsCancellationRequested);
            if (total > 0) _log.LogInformation("Chat encryption in {Tenant}: {Count} older messages sealed.", tenant.Id, total);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.LogWarning(e, "Sealing the older chat messages of {Tenant} failed; it runs again in a minute.", tenant.Id);
        }
    }
}
