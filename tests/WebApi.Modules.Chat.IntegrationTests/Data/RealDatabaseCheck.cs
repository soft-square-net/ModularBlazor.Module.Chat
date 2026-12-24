using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using Ardalis.Result;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate.Specifications;
using soft.square.net.WebApi.Modules.Chat.Core.EncryptionAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ModerationAggregate;
using soft.square.net.WebApi.Modules.Chat.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Chat.UseCases;
using soft.square.net.WebApi.Modules.Chat.UseCases.Conversations;
using soft.square.net.WebApi.Modules.Chat.UseCases.Encryption;
using soft.square.net.WebApi.Modules.Chat.UseCases.Moderation;

namespace soft.square.net.WebApi.Modules.Chat.IntegrationTests.Data;

/// <summary>
/// The module's real per-engine migrations and the encryption flow on real servers (throwaway containers started by hand).
/// Off unless CHAT_REALDB=1. Not part of the normal run.
/// </summary>
public sealed class RealDatabaseCheck
{
    private const string Before = "20261223084532_ChatPairCallHandover"; // the last migration before encryption at rest
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class FakeKeys : ITenantDataKeys
    {
        public string CreateWrapped(string purpose, string tenantId, int version) =>
            $"{purpose}|{tenantId}|{version}|{Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))}";

        public byte[] Unwrap(string purpose, string tenantId, int version, string wrapped)
        {
            var parts = wrapped.Split('|');
            if (parts.Length != 4 || parts[0] != purpose || parts[1] != tenantId || parts[2] != version.ToString()) throw new CryptographicException("Wrong scope.");
            return Convert.FromBase64String(parts[3]);
        }
    }

    private sealed class TestTenant(string id) : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new TenantInfo(id, id, TenantStatus.Active, [], "", "");
        public string? ResolvedBy => "test";
    }

    private static string Server(DatabaseProvider p) => p switch
    {
        DatabaseProvider.PostgreSql => "Host=localhost;Port=55432;Username=postgres;Password=Chat_Test_Pw1!x",
        DatabaseProvider.SqlServer => "Server=localhost,51433;User Id=sa;Password=Chat_Test_Pw1!x;TrustServerCertificate=true;Encrypt=false",
        DatabaseProvider.MySql => "Server=localhost;Port=53306;User ID=root;Password=Chat_Test_Pw1!x",
        _ => "User Id=system;Password=Chat_Test_Pw1!x;Data Source=localhost:51521/FREEPDB1",
    };

    private static void Log(string line)
    {
        var path = Environment.GetEnvironmentVariable("CHAT_REALDB_LOG");
        if (path is not null) File.AppendAllText(path, line + Environment.NewLine);
        Console.WriteLine(line);
    }

    private sealed class Db(DatabaseProvider provider, string name, TenantEfServices services)
    {
        private readonly DatabaseProviderAdapter _adapter = DatabaseProviderAdapter.For(provider);
        public readonly FakeKeys Keys = new();
        public DbContextOptions<ChatDbContext> Options = null!;

        public async Task CreateAsync()
        {
            await _adapter.EnsureDatabaseAsync(Server(provider), name, Ct);
            // As the host sets it up (AddTenantDbContext): the module's own EF service provider for the engine, which also carries
            // the module's interceptors.
            var builder = new DbContextOptionsBuilder<ChatDbContext>();
            _adapter.Use(builder, _adapter.ConnectionString(Server(provider), name), name);
            builder.UseInternalServiceProvider(services.For(provider));
            Options = builder.Options;
        }

        public ChatDbContext For(string tenant) => new(Options, new TestTenant(tenant));

        public ChatDbContext ForEncrypted(string tenant)
        {
            var t = new TestTenant(tenant);
            return new ChatDbContext(Options, t, new ChatCipher(Options, t, NullLogger<ChatCipher>.Instance, Keys));
        }

        public ITenantContext TenantOf(string tenant) => new TestTenant(tenant);

        public async Task MigrateAsync(string tenant, string? target = null)
        {
            await using var context = For(tenant);
            await context.GetService<IMigrator>().MigrateAsync(target, Ct);
        }
    }

    private static IAccessScopes As(string user)
    {
        var access = Substitute.For<IAccessScopes>();
        access.UserId.Returns(user);
        return access;
    }

    /// <summary>Inserts rows into the OLD schema (before encryption at rest) with plain SQL built from the table's real columns.</summary>
    private static async Task<long> SeedAsync(ChatDbContext context, DatabaseProvider provider, Type entity, Dictionary<string, object?> fixedValues, int row)
    {
        var type = context.Model.FindEntityType(entity)!;
        var helper = context.GetService<ISqlGenerationHelper>();
        var table = helper.DelimitIdentifier(type.GetTableName()!, type.GetSchema());
        var connection = context.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open) await connection.OpenAsync(Ct);

        DataTable schema;
        await using (var probe = connection.CreateCommand())
        {
            probe.CommandText = $"SELECT * FROM {table} WHERE 1=0";
            await using var reader = await probe.ExecuteReaderAsync(CommandBehavior.SchemaOnly, Ct);
            schema = reader.GetSchemaTable()!;
        }

        var columns = new List<string>();
        var values = new List<object?>();
        foreach (DataRow column in schema.Rows)
        {
            var name = (string)column["ColumnName"];
            var autoIncrement = schema.Columns.Contains("IsAutoIncrement") && column["IsAutoIncrement"] is true;
            var property = type.GetProperties().FirstOrDefault(p => string.Equals(p.GetColumnName(), name, StringComparison.OrdinalIgnoreCase));
            if (autoIncrement || property?.ValueGenerated == ValueGenerated.OnAdd) continue;
            var nullable = column["AllowDBNull"] is not false && (property?.IsNullable ?? true);
            if (fixedValues.TryGetValue(property?.Name ?? name, out var given)) { columns.Add(name); values.Add(given); continue; }
            if (nullable) continue;
            columns.Add(name);
            values.Add(Filler(provider, (Type)column["DataType"], property, row));
        }

        await using var insert = connection.CreateCommand();
        var marks = values.Select((_, i) => provider == DatabaseProvider.Oracle ? $":p{i}" : $"@p{i}");
        insert.CommandText = $"INSERT INTO {table} ({string.Join(", ", columns.Select(c => helper.DelimitIdentifier(c)))}) VALUES ({string.Join(", ", marks)})";
        for (var i = 0; i < values.Count; i++)
        {
            var p = insert.CreateParameter();
            p.ParameterName = provider == DatabaseProvider.Oracle ? $"p{i}" : $"@p{i}";
            p.Value = values[i] ?? DBNull.Value;
            insert.Parameters.Add(p);
        }
        await insert.ExecuteNonQueryAsync(Ct);

        await using var max = connection.CreateCommand();
        var idColumn = helper.DelimitIdentifier(type.FindProperty("Id")!.GetColumnName());
        max.CommandText = $"SELECT MAX({idColumn}) FROM {table}";
        return Convert.ToInt64(await max.ExecuteScalarAsync(Ct));
    }

    private static object Filler(DatabaseProvider provider, Type clr, IProperty? property, int row)
    {
        var modelType = property?.ClrType;
        if (modelType is not null && Nullable.GetUnderlyingType(modelType) is { } u) modelType = u;
        if (modelType == typeof(Guid))
            return clr == typeof(Guid) ? Guid.NewGuid() : clr == typeof(byte[]) ? Guid.NewGuid().ToByteArray() : Guid.NewGuid().ToString();
        if (modelType is { IsEnum: true })
            return clr == typeof(string) ? Enum.GetNames(modelType)[0] : 0;
        if (clr == typeof(string)) return $"v{row}-{Guid.NewGuid():N}";
        if (clr == typeof(bool)) return false;
        if (clr == typeof(DateTime)) return DateTime.UtcNow;
        if (clr == typeof(DateTimeOffset)) return DateTimeOffset.UtcNow;
        if (clr == typeof(byte[])) return Guid.NewGuid().ToByteArray();
        if (clr == typeof(Guid)) return Guid.NewGuid();
        if (clr == typeof(decimal)) return (decimal)row;
        if (clr == typeof(double)) return (double)row;
        if (clr == typeof(float)) return (float)row;
        if (clr == typeof(long)) return (long)row;
        if (clr == typeof(short)) return (short)row;
        if (clr == typeof(byte)) return (byte)row;
        return row;
    }

    [Theory]
    [InlineData(DatabaseProvider.PostgreSql)]
    [InlineData(DatabaseProvider.SqlServer)]
    [InlineData(DatabaseProvider.MySql)]
    [InlineData(DatabaseProvider.Oracle)]
    public async Task MigrationsAndEncryptionOnARealServer(DatabaseProvider provider)
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("CHAT_REALDB") == "1", "real databases are off");
        var tag = provider + ":";
        using var services = new TenantEfServices(NullLoggerFactory.Instance, [ChatDataInterceptor.Instance]);
        var clock = TimeProvider.System;

        // 1. A fresh database: every migration from nothing.
        var fresh = new Db(provider, "chatfresh_" + Guid.NewGuid().ToString("N")[..8], services);
        await fresh.CreateAsync();
        await fresh.MigrateAsync("fresh");
        await using (var c = fresh.For("fresh")) (await c.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        Log($"{tag} fresh database: all migrations applied");

        // 2. An older database with rows, then the encryption migration on top (widens columns, adds tables).
        var db = new Db(provider, "chatold_" + Guid.NewGuid().ToString("N")[..8], services);
        await db.CreateAsync();
        var tenant = "t" + Guid.NewGuid().ToString("N")[..8];
        await using (var names = db.For(tenant))
        {
            var all = names.Database.GetMigrations().ToList();
            var at = all.FindIndex(m => m.EndsWith("_ChatEncryptionAtRest"));
            Log($"{tag} migrations: {all.Count}, encryption one at {at}");
            await db.MigrateAsync(tenant, all[at - 1]);
        }
        long conversationId;
        await using (var old = db.For(tenant))
        {
            conversationId = await SeedAsync(old, provider, typeof(Conversation), new() { ["TenantId"] = tenant }, 1);
            for (var i = 1; i <= 3; i++)
                await SeedAsync(old, provider, typeof(Message), new() { ["TenantId"] = tenant, ["ConversationId"] = (int)conversationId, ["Text"] = $"قديمة {i}", ["SearchText"] = $"قديمة {i}", ["Seq"] = i }, 10 + i);
        }
        Log($"{tag} old schema seeded with a conversation (id {conversationId}) and 3 messages");
        await db.MigrateAsync(tenant); // the encryption migration, on a table that has rows
        await using (var c = db.For(tenant)) (await c.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        Log($"{tag} encryption migration applied over existing rows");

        await using (var read = db.For(tenant))
        {
            var rows = await read.Messages.AsNoTracking().OrderBy(m => m.Id).ToListAsync(Ct);
            rows.Select(m => m.Text).ShouldBe(["قديمة 1", "قديمة 2", "قديمة 3"]);
            rows.ShouldAllBe(m => m.KeyVersion == 0);
        }
        Log($"{tag} old rows intact, KeyVersion 0");

        // 3. Long values, which the widened columns now take.
        var longText = string.Concat(Enumerable.Repeat("اختبار نص طويل ", 130)).Trim(); // ~1900 characters, near the 2000 the domain allows
        await using (var ctx = db.For(tenant))
        {
            var chat = Conversation.CreateChannel("a", "News", clock.GetUtcNow());
            await new EfRepository<Conversation>(ctx).AddAsync(chat, Ct);
            await new EfRepository<Message>(ctx).AddAsync(chat.Post("a", longText, clock.GetUtcNow()), Ct);
            await new EfRepository<Conversation>(ctx).UpdateAsync(chat, Ct);
        }
        await using (var read = db.For(tenant))
            (await read.Messages.AsNoTracking().Where(m => m.Text.Length > 1500).Select(m => m.Text.Length).SingleAsync(Ct)).ShouldBe(longText.Length);
        Log($"{tag} a {longText.Length}-character message is stored and read back");

        // 4. Switch encryption on, seal everything, read it clear, rotate, seal again.
        await using (var ctx = db.ForEncrypted(tenant))
        {
            var audit = new AuditWriter(new EfRepository<AuditEntry>(ctx), As("admin"), clock);
            var enable = new EnableEncryptionHandler(new EfRepository<ChatEncryptionSettings>(ctx), new EfRepository<ChatDataKey>(ctx), new EfRepository<Message>(ctx),
                ctx.Cipher!, db.TenantOf(tenant), As("admin"), audit, clock, db.Keys);
            (await enable.Handle(new EnableEncryptionCommand(), Ct)).IsSuccess.ShouldBeTrue();
        }
        await RunJobAsync(db, tenant);
        await using (var raw = db.For(tenant))
        {
            var stored = await raw.Messages.AsNoTracking().Select(m => new { m.Text, m.KeyVersion }).ToListAsync(Ct);
            stored.Count.ShouldBe(4);
            stored.ShouldAllBe(m => m.KeyVersion == 1 && m.Text.StartsWith("v1."));
            (await raw.EncryptionSettings.AsNoTracking().Select(s => s.BackfillDone).SingleAsync(Ct)).ShouldBeTrue();
        }
        await using (var read = db.ForEncrypted(tenant))
        {
            _ = read.Cipher!.IsEnabled;
            var texts = (await read.Messages.AsNoTracking().OrderBy(m => m.Id).ToListAsync(Ct)).Select(m => m.Text).ToList();
            texts.Take(3).ShouldBe(["قديمة 1", "قديمة 2", "قديمة 3"]);
            texts[3].ShouldBe(longText);
        }
        Log($"{tag} encryption on: existing rows and the long message sealed (v1) and read back clear");

        await using (var ctx = db.ForEncrypted(tenant))
        {
            var rotate = new RotateEncryptionHandler(new EfRepository<ChatEncryptionSettings>(ctx), new EfRepository<ChatDataKey>(ctx), new EfRepository<Message>(ctx), ctx.Cipher!,
                db.TenantOf(tenant), new AuditWriter(new EfRepository<AuditEntry>(ctx), As("admin"), clock), clock, db.Keys);
            var rotated = await rotate.Handle(new RotateEncryptionCommand(), Ct);
            rotated.IsSuccess.ShouldBeTrue();
        }
        await RunJobAsync(db, tenant);
        await using (var raw = db.For(tenant))
            (await raw.Messages.AsNoTracking().Select(m => m.Text).ToListAsync(Ct)).ShouldAllBe(t => t.StartsWith("v2."));
        await using (var read = db.ForEncrypted(tenant))
        {
            _ = read.Cipher!.IsEnabled;
            (await read.Messages.AsNoTracking().OrderBy(m => m.Id).FirstAsync(Ct)).Text.ShouldBe("قديمة 1"); // entities are opened; a projection of the column is not
        }
        Log($"{tag} rotated to key 2, sealed again and read back clear");
    }

    private static async Task RunJobAsync(Db db, string tenant)
    {
        await using var job = db.ForEncrypted(tenant);
        _ = job.Cipher!.IsEnabled;
        var handler = new EncryptExistingHandler(new EfRepository<ChatEncryptionSettings>(job), new EfRepository<Message>(job), new EfRepository<Conversation>(job),
            new EfRepository<MessageReport>(job), job.Cipher!);
        while ((await handler.Handle(new EncryptExistingCommand(2), Ct)).Value > 0) { }
        await handler.Handle(new EncryptExistingCommand(2), Ct);
    }
}
