using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Chat.Core.ConversationAggregate;

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Config;

public sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> chat)
    {
        chat.ToTable("conversations");
        chat.Property(c => c.Kind).HasConversion<int>();
        chat.Property(c => c.Title).HasMaxLength(Conversation.TitleMaxLength);
        chat.Property(c => c.Key).HasMaxLength(Conversation.KeyMaxLength).IsRequired();
        chat.Property(c => c.CreatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        // Room for a sealed preview (about a third larger, plus the nonce and tag).
        chat.Property(c => c.LastMessagePreview).HasMaxLength(600);
        chat.Property(c => c.LastSeq).IsConcurrencyToken();
        chat.Property(c => c.PeerTenantId).HasMaxLength(100);
        chat.Property(c => c.PeerUserId).HasMaxLength(DataSchemaConstants.UserIdLength);
        chat.Property(c => c.PeerName).HasMaxLength(Conversation.TitleMaxLength);

        // One direct chat per pair, per tenant (each tenant has its own database; the platform's filter scopes the rest).
        chat.HasIndex(c => new { c.TenantId, c.Key }).IsUnique(); // with the tenant: two tenants may share one database

        chat.HasMany(c => c.Members).WithOne().HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
        chat.Navigation(c => c.Members).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public sealed class ConversationMemberConfiguration : IEntityTypeConfiguration<ConversationMember>
{
    public void Configure(EntityTypeBuilder<ConversationMember> member)
    {
        member.ToTable("members");
        member.Property(m => m.UserId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        member.Property(m => m.Role).HasConversion<int>();
        member.HasIndex(m => new { m.ConversationId, m.UserId }).IsUnique();
        member.HasIndex(m => m.UserId); // "my conversations"
    }
}

public sealed class MessageConfiguration : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> message)
    {
        message.ToTable("messages");
        message.Property(m => m.SenderId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        // Not bounded in the database: a sealed text is about a third longer than the clear one (the domain still allows 2000 characters).
        message.Property(m => m.Text).IsRequired();
        message.Property(m => m.KeyVersion).HasDefaultValue(0);
        message.Property(m => m.MentionsCsv).HasMaxLength(1500).IsRequired();
        message.Property(m => m.ExternalId).HasMaxLength(40).IsRequired();
        message.HasIndex(m => new { m.ConversationId, m.ExternalId });
        message.Property(m => m.AttachmentsJson).HasMaxLength(3000).IsRequired();
        message.Ignore(m => m.Attachments);
        message.Property(m => m.SearchText).HasMaxLength(Conversation.TextMaxLength).IsRequired();
        message.Ignore(m => m.Mentions);
        message.Ignore(m => m.IsDeleted);
        message.HasOne<Conversation>().WithMany().HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
        message.HasIndex(m => new { m.ConversationId, m.Seq }).IsUnique();
    }
}

/// <summary>Column sizes shared by the mappings.</summary>
public static class DataSchemaConstants
{
    /// <summary>A user id (the token's <c>sub</c>).</summary>
    public const int UserIdLength = 128;
}
