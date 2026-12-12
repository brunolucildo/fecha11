using Fecha11.Modules.Chat.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Fecha11.Modules.Chat.Infrastructure;

/// <summary>Configuração EF Core de <see cref="ChatMessage"/> (spec 0026).</summary>
public sealed class ChatMessageConfiguration : IEntityTypeConfiguration<ChatMessage>
{
    public const int TextMaxLength = 2000;

    public void Configure(EntityTypeBuilder<ChatMessage> builder)
    {
        builder.ToTable("ChatMessages");
        builder.HasKey(message => message.Id);
        builder.Property(message => message.Id).ValueGeneratedOnAdd();
        builder.Property(message => message.Text).HasMaxLength(TextMaxLength);
        builder.HasIndex(message => new { message.OccurrenceId, message.Id }).HasDatabaseName("IX_ChatMessages_OccurrenceId_Id");
        builder.HasIndex(message => message.AuthorId).HasDatabaseName("IX_ChatMessages_AuthorId");
    }
}

/// <summary>Configuração EF Core de <see cref="ChatReadState"/> (spec 0026).</summary>
public sealed class ChatReadStateConfiguration : IEntityTypeConfiguration<ChatReadState>
{
    public void Configure(EntityTypeBuilder<ChatReadState> builder)
    {
        builder.ToTable("ChatReadStates");
        builder.HasKey(state => new { state.OccurrenceId, state.UserId });
        builder.HasIndex(state => state.UserId).HasDatabaseName("IX_ChatReadStates_UserId");
    }
}
