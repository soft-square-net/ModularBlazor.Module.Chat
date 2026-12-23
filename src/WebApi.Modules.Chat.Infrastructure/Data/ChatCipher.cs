using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Chat.Core.EncryptionAggregate;

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data;

/// <summary>
/// The tenant's cipher: what the switch says and the data keys, loaded from the tenant's database (a second, short-lived
/// context, so reading it never disturbs a query that is running) and kept for a minute per tenant. Keys are unwrapped
/// with the host's key ring (<see cref="ITenantDataKeys"/>). Several replicas see a change of the switch within a minute.
/// </summary>
public sealed class ChatCipher(DbContextOptions<ChatDbContext> options, ITenantContext tenant, ILogger<ChatCipher> log, ITenantDataKeys? keys = null) : IChatCipher
{
    internal const string KeyPurpose = "chat.messages";
    public const string Unreadable = "[encrypted: key unavailable]";
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(1);
    private static readonly ConcurrentDictionary<string, Loaded> Cache = new();

    private sealed record Loaded(DateTimeOffset At, bool Enabled, int Active, IReadOnlyDictionary<int, byte[]> Keys);

    public bool IsEnabled => State()?.Enabled == true;
    public int ActiveVersion => State() is { Enabled: true } s ? s.Active : 0;

    public void Refresh()
    {
        if (tenant.Tenant?.Id is { } id) Cache.TryRemove(id, out _);
    }

    public string Seal(string field, string clear)
    {
        if (clear.Length == 0 || State() is not { Enabled: true } s || !s.Keys.TryGetValue(s.Active, out var key)) return clear;
        return TenantDataCipher.Seal(key, s.Active, clear, Aad(field));
    }

    public string Open(string field, string stored)
    {
        if (!TenantDataCipher.IsSealed(stored)) return stored;
        try
        {
            var keysByVersion = State()?.Keys;
            return TenantDataCipher.Open(v => keysByVersion is not null && keysByVersion.TryGetValue(v, out var k) ? k : throw new CryptographicException($"Key version {v} is not available."),
                stored, Aad(field));
        }
        catch (CryptographicException e)
        {
            log.LogError(e, "A sealed {Field} of tenant {Tenant} cannot be opened (key ring or key missing, or the value changed).", field, tenant.Tenant?.Id);
            return Unreadable;
        }
    }

    private string Aad(string field) => $"{tenant.Tenant?.Id}|{field}";

    private Loaded? State()
    {
        if (tenant.Tenant?.Id is not { Length: > 0 } id) return null;
        if (Cache.TryGetValue(id, out var cached) && DateTimeOffset.UtcNow - cached.At < Ttl) return cached;
        var loaded = Load(id);
        Cache[id] = loaded;
        return loaded;
    }

    private Loaded Load(string id)
    {
        using var db = new ChatDbContext(options, tenant); // no cipher: reading these rows needs none
        var settings = db.EncryptionSettings.AsNoTracking().FirstOrDefault();
        var unwrapped = new Dictionary<int, byte[]>();
        if (settings is { Enabled: true })
        {
            if (keys is null) log.LogError("Encryption is on for tenant {Tenant}, but the host does not provide ITenantDataKeys (needs platform 1.0.0-preview.45 or later).", id);
            else
                foreach (var key in db.DataKeys.AsNoTracking().ToList())
                {
                    try { unwrapped[key.Version] = keys.Unwrap(KeyPurpose, id, key.Version, key.Wrapped); }
                    catch (CryptographicException e) { log.LogError(e, "Data key {Version} of tenant {Tenant} cannot be unwrapped (is the host key ring the one that wrapped it?).", key.Version, id); }
                }
        }
        return new Loaded(DateTimeOffset.UtcNow, settings is { Enabled: true } && unwrapped.ContainsKey(settings.ActiveKeyVersion), settings?.ActiveKeyVersion ?? 0, unwrapped);
    }
}
