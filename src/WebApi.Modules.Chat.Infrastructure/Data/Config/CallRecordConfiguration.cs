using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Chat.Core.CallAggregate;

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Config;

public sealed class CallRecordConfiguration : IEntityTypeConfiguration<CallRecord>
{
    public void Configure(EntityTypeBuilder<CallRecord> call)
    {
        call.ToTable("call_records");
        call.Property(c => c.StartedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        call.HasIndex(c => new { c.TenantId, c.ConversationId, c.StartedAt });
    }
}

public sealed class PairCallRecordConfiguration : IEntityTypeConfiguration<PairCallRecord>
{
    public void Configure(EntityTypeBuilder<PairCallRecord> call)
    {
        call.ToTable("pair_call_records");
        call.Property(c => c.PairId).HasMaxLength(64);
        call.Property(c => c.StartedBy).HasMaxLength(PairCallRecord.IdentityMaxLength);
        call.Property(c => c.StartedByName).HasMaxLength(PairCallRecord.NameMaxLength);
        call.HasIndex(c => new { c.TenantId, c.PairId, c.StartedAt });
        call.HasIndex(c => new { c.TenantId, c.HandoverPending });
    }
}
