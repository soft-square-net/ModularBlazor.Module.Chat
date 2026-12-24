using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging.Abstractions;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Chat.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Chat.IntegrationTests.Data;

/// <summary>
/// The host runs the module's context on the module's own EF service provider (AddTenantDbContext). EF refuses a singleton
/// interceptor (the materialization one that opens sealed values) in the options there, so the module registers it in its
/// container and the platform puts it into that provider. A context that adds it itself fails on first use, on every engine,
/// which SQLite (EF's own provider) never shows. No database is needed for this.
/// </summary>
public sealed class HostServiceProvider
{
    private sealed class TestTenant : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new TenantInfo("t", "t", TenantStatus.Active, [], "", "");
        public string? ResolvedBy => "test";
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql)]
    [InlineData(DatabaseProvider.SqlServer)]
    [InlineData(DatabaseProvider.MySql)]
    [InlineData(DatabaseProvider.Oracle)]
    public void TheContextBuildsOnTheModulesOwnProviderWithTheInterceptor(DatabaseProvider provider)
    {
        using var services = new TenantEfServices(NullLoggerFactory.Instance, [ChatDataInterceptor.Instance]);
        var builder = new DbContextOptionsBuilder<ChatDbContext>();
        DatabaseProviderAdapter.For(provider).Use(builder, "Host=localhost;Database=none", "none");
        builder.UseInternalServiceProvider(services.For(provider));

        using var context = new ChatDbContext(builder.Options, new TestTenant());

        context.GetService<IModel>().FindEntityType(typeof(Core.ConversationAggregate.Message)).ShouldNotBeNull();
    }
}
