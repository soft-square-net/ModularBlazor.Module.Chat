using System.Reflection;
using Microsoft.EntityFrameworkCore;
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

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.AddInterceptors(ChatDataInterceptor.Instance);
    }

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

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
}
