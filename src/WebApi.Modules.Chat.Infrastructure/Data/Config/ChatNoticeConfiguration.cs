using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Config;

public sealed class ChatNoticeConfiguration : IEntityTypeConfiguration<ChatNotice>
{
    public void Configure(EntityTypeBuilder<ChatNotice> notice)
    {
        notice.ToTable("notices");
        notice.Property(n => n.UserId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        notice.HasIndex(n => new { n.TenantId, n.UserId, n.ConversationId }).IsUnique(); // one per person and chat, kept up to date
    }
}
