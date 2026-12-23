using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Chat.Core.ModerationAggregate;

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Config;

public sealed class MessageReportConfiguration : IEntityTypeConfiguration<MessageReport>
{
    public void Configure(EntityTypeBuilder<MessageReport> report)
    {
        report.ToTable("reports");
        report.Property(r => r.SenderId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        report.Property(r => r.ReporterId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        report.Property(r => r.ResolvedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        report.Property(r => r.Reason).HasMaxLength(20).IsRequired();
        report.Property(r => r.Status).HasMaxLength(12).IsRequired();
        report.Property(r => r.Note).HasMaxLength(900);
        report.Property(r => r.PeerOutcome).HasMaxLength(12).IsRequired().HasDefaultValue("");
        report.Property(r => r.ResolutionNote).HasMaxLength(500);
        report.Property(r => r.TextCopy).IsRequired();
        report.HasIndex(r => new { r.TenantId, r.Status });
        report.HasIndex(r => new { r.TenantId, r.ReporterId, r.ConversationId, r.Seq }).IsUnique(); // one report per person and message
    }
}

public sealed class LegalHoldConfiguration : IEntityTypeConfiguration<LegalHold>
{
    public void Configure(EntityTypeBuilder<LegalHold> hold)
    {
        hold.ToTable("holds");
        hold.Property(h => h.Scope).HasMaxLength(12).IsRequired();
        hold.Property(h => h.Target).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        hold.Property(h => h.Reason).HasMaxLength(500).IsRequired();
        hold.Property(h => h.CreatedBy).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        hold.Property(h => h.ReleasedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        hold.HasIndex(h => new { h.TenantId, h.ReleasedAt });
    }
}

public sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> entry)
    {
        entry.ToTable("audit");
        entry.Property(a => a.Action).HasMaxLength(40).IsRequired();
        entry.Property(a => a.ActorId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        entry.Property(a => a.Target).HasMaxLength(200).IsRequired();
        entry.Property(a => a.Reason).HasMaxLength(500);
        entry.HasIndex(a => new { a.TenantId, a.At });
    }
}

public sealed class EraseRequestConfiguration : IEntityTypeConfiguration<EraseRequest>
{
    public void Configure(EntityTypeBuilder<EraseRequest> request)
    {
        request.ToTable("erase_requests");
        request.Property(r => r.UserId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        request.HasIndex(r => new { r.TenantId, r.UserId, r.CompletedAt });
    }
}

public sealed class ChatEncryptionSettingsConfiguration : IEntityTypeConfiguration<Core.EncryptionAggregate.ChatEncryptionSettings>
{
    public void Configure(EntityTypeBuilder<Core.EncryptionAggregate.ChatEncryptionSettings> settings)
    {
        settings.ToTable("encryption_settings");
        settings.Property(s => s.EnabledBy).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
    }
}

public sealed class ChatDataKeyConfiguration : IEntityTypeConfiguration<Core.EncryptionAggregate.ChatDataKey>
{
    public void Configure(EntityTypeBuilder<Core.EncryptionAggregate.ChatDataKey> key)
    {
        key.ToTable("data_keys");
        key.Property(k => k.Wrapped).HasMaxLength(500).IsRequired();
        key.HasIndex(k => new { k.TenantId, k.Version }).IsUnique();
    }
}
