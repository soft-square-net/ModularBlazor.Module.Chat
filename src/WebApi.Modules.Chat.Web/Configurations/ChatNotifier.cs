using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Activity;

namespace soft.square.net.WebApi.Modules.Chat.Web.Configurations;

/// <summary>
/// Every <see cref="ChatOptions.NoticeInterval"/>, makes the notices (and, when switched on, the mail digest) of every active tenant,
/// in a tenant scope of the module's own provider. Safe on every replica: a notice is made once per newest message.
/// </summary>
internal sealed class ChatNotifier(IServiceProvider services, ITenantDirectory tenants, IOptions<ChatOptions> options, TimeProvider clock, ILoggerFactory loggers) : BackgroundService
{
    private readonly ILogger _log = loggers.CreateLogger("soft.square.net.WebApi.Modules.Chat.Notifier");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.NoticeInterval;
        if (interval <= TimeSpan.Zero) return;
        try
        {
            while (true)
            {
                await Task.Delay(interval, clock, stoppingToken);
                foreach (var tenant in tenants.All.Where(t => t.IsActive))
                {
                    try
                    {
                        await using var scope = services.CreateTenantScope(tenant);
                        var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new MakeNoticesCommand(), stoppingToken);
                        if (result.IsSuccess && result.Value > 0) _log.LogInformation("Chat notices of {Tenant}: {Count} made or updated.", tenant.Id, result.Value);
                    }
                    catch (Exception e) when (e is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                    {
                        _log.LogWarning(e, "Chat notices of {Tenant} failed; they run again in {Interval}.", tenant.Id, interval);
                    }
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }
}
