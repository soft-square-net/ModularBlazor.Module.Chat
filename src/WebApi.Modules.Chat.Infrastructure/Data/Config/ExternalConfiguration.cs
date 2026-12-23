using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Chat.Core.ExternalAggregate;

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Config;

public sealed class ChatProfileConfiguration : IEntityTypeConfiguration<ChatProfile>
{
    public void Configure(EntityTypeBuilder<ChatProfile> profile)
    {
        profile.ToTable("profiles");
        profile.Property(p => p.UserId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        profile.Property(p => p.Handle).HasMaxLength(ChatProfile.HandleMaxLength).IsRequired();
        profile.HasIndex(p => new { p.TenantId, p.UserId }).IsUnique();
        profile.HasIndex(p => new { p.TenantId, p.Handle }); // looked up by exact handle
    }
}

public sealed class ExternalPolicyConfiguration : IEntityTypeConfiguration<ExternalPolicy>
{
    public void Configure(EntityTypeBuilder<ExternalPolicy> policy)
    {
        policy.ToTable("external_policy");
        policy.Property(p => p.Mode).HasConversion<int>();
        policy.Property(p => p.TenantsCsv).HasMaxLength(ExternalPolicy.ListMaxLength).IsRequired();
        policy.Ignore(p => p.Tenants);
    }
}

public sealed class ExternalInvitationConfiguration : IEntityTypeConfiguration<ExternalInvitation>
{
    public void Configure(EntityTypeBuilder<ExternalInvitation> invitation)
    {
        invitation.ToTable("external_invitations");
        invitation.Property(i => i.PairId).HasMaxLength(40).IsRequired();
        invitation.Property(i => i.Direction).HasConversion<int>();
        invitation.Property(i => i.Status).HasConversion<int>();
        invitation.Property(i => i.LocalUserId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        invitation.Property(i => i.OtherTenantId).HasMaxLength(100).IsRequired();
        invitation.Property(i => i.OtherUserId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        invitation.Property(i => i.OtherName).HasMaxLength(120).IsRequired();
        invitation.Property(i => i.Note).HasMaxLength(ExternalInvitation.NoteMaxLength).IsRequired();
        invitation.HasIndex(i => i.LocalUserId);
        invitation.HasIndex(i => new { i.TenantId, i.PairId, i.Direction }).IsUnique();
    }
}

public sealed class ExternalBlockConfiguration : IEntityTypeConfiguration<ExternalBlock>
{
    public void Configure(EntityTypeBuilder<ExternalBlock> block)
    {
        block.ToTable("external_blocks");
        block.Property(b => b.UserId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        block.Property(b => b.BlockedTenantId).HasMaxLength(100).IsRequired();
        block.Property(b => b.BlockedUserId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        block.HasIndex(b => new { b.TenantId, b.UserId, b.BlockedTenantId, b.BlockedUserId }).IsUnique();
    }
}

public sealed class ExternalCallGuestConfiguration : IEntityTypeConfiguration<ExternalCallGuest>
{
    public void Configure(EntityTypeBuilder<ExternalCallGuest> guest)
    {
        guest.ToTable("external_call_guests");
        guest.Property(g => g.PairId).HasMaxLength(40).IsRequired();
        guest.Property(g => g.Direction).HasConversion<int>();
        guest.Property(g => g.Status).HasConversion<int>();
        guest.Property(g => g.UserId).HasMaxLength(DataSchemaConstants.UserIdLength).IsRequired();
        guest.Property(g => g.Name).HasMaxLength(ExternalCallGuest.NameMaxLength).IsRequired();
        guest.HasIndex(g => new { g.TenantId, g.PairId, g.Direction });
        guest.HasIndex(g => new { g.TenantId, g.UserId, g.Direction });
    }
}

