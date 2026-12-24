using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.EncryptionAggregate;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data;

/// <summary>
/// The module's tenant data: schema "chat" in each tenant's database (table prefix on engines without schemas).
/// The platform's <see cref="TenantDbContext"/> adds the tenant filter on every <c>ITenantOwned</c> entity, stamps the
/// tenant on save and dispatches domain events. The entity mappings are the <c>IEntityTypeConfiguration</c> classes in
/// <c>Data/Config</c>; the migrations, one set per engine, are in <c>Data/Migrations/&lt;Provider&gt;</c>.
/// </summary>
public sealed class ChatDbContext(DbContextOptions<ChatDbContext> options, ITenantContext tenant, IChatCipher? cipher = null) : TenantDbContext(options, tenant)
{
    protected override string Schema => "chat";

    /// <summary>Seals what is saved and opens what is read while the tenant's encryption switch is on (see <see cref="ChatDataInterceptor"/>); null: no encryption (design time, tests).</summary>
    public IChatCipher? Cipher => cipher;

    public DbSet<Core.EncryptionAggregate.ChatEncryptionSettings> EncryptionSettings => Set<Core.EncryptionAggregate.ChatEncryptionSettings>();
    public DbSet<Core.EncryptionAggregate.ChatDataKey> DataKeys => Set<Core.EncryptionAggregate.ChatDataKey>();

    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationMember> Members => Set<ConversationMember>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<ChatNotice> Notices => Set<ChatNotice>();
    public DbSet<Core.ModerationAggregate.MessageReport> Reports => Set<Core.ModerationAggregate.MessageReport>();
    public DbSet<Core.ModerationAggregate.LegalHold> Holds => Set<Core.ModerationAggregate.LegalHold>();
    public DbSet<Core.ModerationAggregate.AuditEntry> Audit => Set<Core.ModerationAggregate.AuditEntry>();
    public DbSet<Core.ModerationAggregate.EraseRequest> EraseRequests => Set<Core.ModerationAggregate.EraseRequest>();
    public DbSet<Core.CallAggregate.CallRecord> CallRecords => Set<Core.CallAggregate.CallRecord>();
    public DbSet<Core.CallAggregate.PairCallRecord> PairCallRecords => Set<Core.CallAggregate.PairCallRecord>();
    public DbSet<ChatProfile> Profiles => Set<ChatProfile>();
    public DbSet<ExternalPolicy> ExternalPolicies => Set<ExternalPolicy>();
    public DbSet<ExternalInvitation> ExternalInvitations => Set<ExternalInvitation>();
    public DbSet<ExternalBlock> ExternalBlocks => Set<ExternalBlock>();
    public DbSet<ExternalCallGuest> ExternalCallGuests => Set<ExternalCallGuest>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());

        if (Database.ProviderName == "Oracle.EntityFrameworkCore")
        {
            // Oracle maps an unbounded string to NVARCHAR2(2000), and a sealed message (see ChatDataInterceptor) is longer than
            // the 2000 characters it may hold: it would be cut off, and the cut value cannot be opened. These two take NCLOB.
            modelBuilder.Entity<Message>().Property(m => m.Text).HasColumnType("NCLOB");
            modelBuilder.Entity<Core.ModerationAggregate.MessageReport>().Property(r => r.TextCopy).HasColumnType("NCLOB");

            // Oracle stores '' as NULL, and many of this module's strings are empty by design (a preview, a search text, an
            // empty attachment list): every plain string column takes NULL on Oracle, and a NULL is read back as "". Keys,
            // foreign keys and the tenant stay required (their values are never empty).
            var emptyAsNull = new EmptyStringAsNull();
            foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(e => e.GetProperties())
                         .Where(p => p.ClrType == typeof(string) && !p.IsKey() && !p.IsForeignKey() && p.Name != nameof(Conversation.TenantId)))
            {
                property.IsNullable = true;
                property.SetValueConverter(emptyAsNull);
            }
        }
    }
}

/// <summary>Oracle stores '' as NULL: a string goes in as is (an empty one becomes NULL) and a NULL comes back as "".</summary>
internal sealed class EmptyStringAsNull() : ValueConverter<string, string>(v => v, v => v ?? "")
{
    public override bool ConvertsNulls => true;
}
