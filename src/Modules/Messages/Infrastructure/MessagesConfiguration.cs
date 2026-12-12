using Fecha11.Modules.Messages.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Messages.Infrastructure;

public sealed class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> builder)
    {
        builder.ToTable("Conversations", table => table.HasCheckConstraint("CK_Conversations_Order", "\"UserLowId\" < \"UserHighId\""));
        builder.HasKey(c => c.Id);
        builder.HasIndex(c => new { c.UserLowId, c.UserHighId }).IsUnique().HasDatabaseName("UX_Conversations_Pair");
        builder.HasIndex(c => new { c.UserLowId, c.LastMessageAt }).IsDescending(false, true).HasDatabaseName("IX_Conversations_Low_LastMessageAt");
        builder.HasIndex(c => new { c.UserHighId, c.LastMessageAt }).IsDescending(false, true).HasDatabaseName("IX_Conversations_High_LastMessageAt");
    }
}

public sealed class ConversationMessageConfiguration : IEntityTypeConfiguration<ConversationMessage>
{
    public const int TextMaxLength = 2000;

    public void Configure(EntityTypeBuilder<ConversationMessage> builder)
    {
        builder.ToTable("ConversationMessages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedOnAdd();
        builder.Property(m => m.Text).HasMaxLength(TextMaxLength);
        builder.HasIndex(m => new { m.ConversationId, m.Id }).HasDatabaseName("IX_ConversationMessages_ConversationId_Id");
        builder.HasIndex(m => m.AuthorId).HasDatabaseName("IX_ConversationMessages_AuthorId");
    }
}

public sealed class ConversationReadStateConfiguration : IEntityTypeConfiguration<ConversationReadState>
{
    public void Configure(EntityTypeBuilder<ConversationReadState> builder)
    {
        builder.ToTable("ConversationReadStates");
        builder.HasKey(s => new { s.ConversationId, s.UserId });
        builder.HasIndex(s => s.UserId).HasDatabaseName("IX_ConversationReadStates_UserId");
    }
}

public sealed class UserBlockConfiguration : IEntityTypeConfiguration<UserBlock>
{
    public void Configure(EntityTypeBuilder<UserBlock> builder)
    {
        builder.ToTable("UserBlocks");
        builder.HasKey(b => new { b.BlockerId, b.BlockedId });
        builder.HasIndex(b => b.BlockedId).HasDatabaseName("IX_UserBlocks_BlockedId");
    }
}

public sealed class UserReportConfiguration : IEntityTypeConfiguration<UserReport>
{
    public const int ReasonMaxLength = 500;

    public void Configure(EntityTypeBuilder<UserReport> builder)
    {
        builder.ToTable("UserReports");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.TargetType).HasMaxLength(30).IsRequired();
        builder.Property(r => r.Reason).HasMaxLength(ReasonMaxLength);
        builder.Property(r => r.EvidenceJson).HasColumnType("jsonb").IsRequired();
        builder.HasIndex(r => new { r.ReporterId, r.ConversationId, r.CreatedAt }).HasDatabaseName("IX_UserReports_Reporter_Conversation");
        builder.HasIndex(r => r.ReportedUserId).HasDatabaseName("IX_UserReports_ReportedUserId");
    }
}
