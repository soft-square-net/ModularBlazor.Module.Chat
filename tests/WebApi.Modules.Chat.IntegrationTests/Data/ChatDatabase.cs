using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Chat.IntegrationTests.Data;

/// <summary>
/// One in-memory SQLite database with the module's model (EnsureCreated, not the per-provider migrations: those are
/// checked with <c>dotnet ef migrations has-pending-model-changes</c>). Each <see cref="For"/> call is a new context,
/// as a new request would get, for the given tenant.
/// </summary>
public sealed class ChatDatabase : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly DbContextOptions<ChatDbContext> _options;

    public ChatDatabase()
    {
        _connection.Open();
        _options = new DbContextOptionsBuilder<ChatDbContext>().UseSqlite(_connection).AddInterceptors(ChatDataInterceptor.Instance).Options; // EF builds its own provider here, so the options may carry it
        using var context = For("acme");
        context.Database.EnsureCreated();
    }

    public ChatDbContext For(string? tenantId) => new(_options, new TestTenant(tenantId));

    /// <summary>The tenant context a request for this tenant would have.</summary>
    public ITenantContext TenantOf(string tenantId) => new TestTenant(tenantId);

    public ChatCipher CipherFor(string tenantId, ITenantDataKeys? keys) =>
        new(_options, new TestTenant(tenantId), Microsoft.Extensions.Logging.Abstractions.NullLogger<ChatCipher>.Instance, keys);

    /// <summary>A context with the tenant's cipher, as the module's container builds it: it seals on save and opens on read while the tenant's switch is on.</summary>
    public ChatDbContext ForEncrypted(string tenantId, ITenantDataKeys? keys)
    {
        var tenant = new TestTenant(tenantId);
        return new ChatDbContext(_options, tenant, new ChatCipher(_options, tenant, Microsoft.Extensions.Logging.Abstractions.NullLogger<ChatCipher>.Instance, keys));
    }

    public void Dispose() => _connection.Dispose();

    private sealed class TestTenant(string? id) : ITenantContext
    {
        public TenantInfo? Tenant { get; } = id is null ? null : new TenantInfo(id, id, TenantStatus.Active, [], "", "");
        public string? ResolvedBy => "test";
    }
}
