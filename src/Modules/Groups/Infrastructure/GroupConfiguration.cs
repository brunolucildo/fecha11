using Fecha11.Modules.Groups.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Groups.Infrastructure;

/// <summary>Configuração EF Core de <see cref="Group"/> (spec 0024).</summary>
public sealed class GroupConfiguration : IEntityTypeConfiguration<Group>
{
    public const int NameMaxLength = 60;

    public void Configure(EntityTypeBuilder<Group> builder)
    {
        builder.ToTable("Groups");
        builder.HasKey(group => group.Id);
        builder.Property(group => group.Id).ValueGeneratedNever();
        builder.Property(group => group.Name).IsRequired().HasMaxLength(NameMaxLength);
        builder.HasIndex(group => group.CreatorId).HasDatabaseName("IX_Groups_CreatorId");
    }
}

/// <summary>Configuração EF Core de <see cref="GroupMember"/> (spec 0024).</summary>
public sealed class GroupMemberConfiguration : IEntityTypeConfiguration<GroupMember>
{
    public void Configure(EntityTypeBuilder<GroupMember> builder)
    {
        builder.ToTable("GroupMembers");
        builder.HasKey(member => member.Id);
        builder.Property(member => member.Id).ValueGeneratedNever();
        builder.Property(member => member.Role).HasConversion<short>();
        builder.Property(member => member.Status).HasConversion<short>();

        // Excluir o grupo (R10) leva todas as associações junto, sem remover um a um.
        builder.HasOne<Group>().WithMany().HasForeignKey(member => member.GroupId).OnDelete(DeleteBehavior.Cascade);

        // Defesa final contra duplicata (um vínculo por usuário/grupo), mesmo em disputa.
        builder.HasIndex(member => new { member.GroupId, member.UserId })
            .IsUnique()
            .HasDatabaseName("UX_GroupMembers_GroupId_UserId");
        builder.HasIndex(member => new { member.UserId, member.Status }).HasDatabaseName("IX_GroupMembers_UserId_Status");
    }
}
