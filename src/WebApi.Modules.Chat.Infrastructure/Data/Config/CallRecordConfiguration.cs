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
