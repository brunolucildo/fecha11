using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Achievements.Domain;
using Fecha11.Modules.Chat.Domain;
using Fecha11.Modules.Groups.Domain;
using Fecha11.Modules.Messages.Domain;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Modules.Reviews.Domain;
using Fecha11.Modules.Subscriptions.Domain;
using Fecha11.Modules.Users.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Api.Infrastructure;

/// <summary>
/// Centraliza, só no host, a integridade referencial (FK) entre entidades de
/// módulos diferentes (ADR 0008). Nenhum módulo referencia o assembly de
/// outro módulo (ADR 0003/0007); só o host conhece os dois lados e pode usar
/// o tipo concreto de ambas as entidades na Fluent API.
///
/// Regra para qualquer relação cross-módulo futura adicionada aqui (ex.:
/// <c>Match.OrganizerId</c> → <c>AspNetUsers.Id</c>): usar
/// <see cref="DeleteBehavior.Restrict"/> por padrão — usuários são
/// anonimizados, nunca apagados fisicamente (`.docs/SECURITY.md`/`DATA.md`),
/// então "apagar usuário" nunca deve cascatear para dado de negócio de outro
/// módulo. A relação com <see cref="UserProfile"/> abaixo é a única exceção
/// justificada: o perfil não tem existência própria sem o usuário.
/// </summary>
internal static class CrossModuleRelationships
{
    public static void Configure(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<UserProfile>()
            .HasOne<ApplicationUser>()
            .WithOne()
            .HasForeignKey<UserProfile>(profile => profile.Id)
            .OnDelete(DeleteBehavior.Cascade);

        // Match.OrganizerId -> AspNetUsers.Id (spec 0006): Restrict, não
        // Cascade — usuários são anonimizados, nunca apagados fisicamente, a
        // exclusão de um usuário nunca pode cascatear para apagar partidas.
        modelBuilder.Entity<Match>()
            .HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(match => match.OrganizerId)
            .OnDelete(DeleteBehavior.Restrict);

        // MatchReservation.OccurrenceId -> MatchOccurrences.Id (spec 0010, D1):
        // Cascade — a ocorrência nunca é apagada fisicamente (cancelar só muda
        // status); mantém a limpeza dos testes simples.
        modelBuilder.Entity<MatchReservation>()
            .HasOne<MatchOccurrence>()
            .WithMany()
            .HasForeignKey(reservation => reservation.OccurrenceId)
            .OnDelete(DeleteBehavior.Cascade);

        // MatchReservation.UserId -> AspNetUsers.Id: Restrict, usuários são
        // anonimizados, nunca apagados fisicamente.
        modelBuilder.Entity<MatchReservation>()
            .HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(reservation => reservation.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // Notification.UserId -> AspNetUsers.Id (spec 0018): Restrict, usuários
        // são anonimizados, nunca apagados fisicamente.
        modelBuilder.Entity<Notification>()
            .HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(notification => notification.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // PushSubscription.UserId -> AspNetUsers.Id (spec 0020): Cascade, exceção
        // justificada como a de UserProfile — a assinatura de push não tem existência
        // própria sem o usuário. Como o usuário é anonimizado e não apagado, a
        // anonimização (ainda inexistente) DEVE apagar as assinaturas do titular
        // (`.docs/DATA.md`/`SECURITY.md`); a Cascade cobre só um delete físico.
        modelBuilder.Entity<PushSubscription>()
            .HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(subscription => subscription.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        // Review.AuthorId / Review.OrganizerId -> AspNetUsers.Id e Review.OccurrenceId ->
        // MatchOccurrences.Id (spec 0021): Restrict nos três (usuários são anonimizados,
        // nunca apagados; ocorrência não é apagada).
        modelBuilder.Entity<Review>()
            .HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(review => review.AuthorId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Review>()
            .HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(review => review.OrganizerId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Review>()
            .HasOne<MatchOccurrence>()
            .WithMany()
            .HasForeignKey(review => review.OccurrenceId)
            .OnDelete(DeleteBehavior.Restrict);

        // UserBadge.UserId -> AspNetUsers.Id (spec 0023): Restrict (usuários são anonimizados, nunca
        // apagados). Obrigação da futura anonimização/exclusão de conta: apagar os `UserBadges` do titular.
        modelBuilder.Entity<UserBadge>()
            .HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(badge => badge.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // Group.CreatorId e GroupMember.UserId -> AspNetUsers.Id (spec 0024): Restrict (usuários são
        // anonimizados, nunca apagados). Obrigação da futura anonimização/exclusão de conta: remover os
        // `GroupMembers` do titular e excluir os grupos que ele criou.
        modelBuilder.Entity<Group>()
            .HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(group => group.CreatorId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<GroupMember>()
            .HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(member => member.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // Chat (spec 0026, ADR 0030): as mensagens e os estados de leitura somem junto com a ocorrência
        // (Cascade); AuthorId/UserId -> AspNetUsers.Id é Restrict (usuários são anonimizados, nunca apagados).
        // Obrigação da futura anonimização/exclusão de conta: apagar o texto (Text = null) das mensagens do
        // titular e remover os `ChatReadStates` dele.
        modelBuilder.Entity<ChatMessage>()
            .HasOne<MatchOccurrence>()
            .WithMany()
            .HasForeignKey(message => message.OccurrenceId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ChatMessage>()
            .HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(message => message.AuthorId)
            .OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ChatReadState>()
            .HasOne<MatchOccurrence>()
            .WithMany()
            .HasForeignKey(state => state.OccurrenceId)
            .OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ChatReadState>()
            .HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(state => state.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        // Mensagens diretas (spec 0027, ADR 0031): mensagens e estados somem com a conversa (Cascade); todo usuário
        // é Restrict (anonimizado, nunca apagado). `UserReports` não tem FK para a conversa (a evidência sobrevive).
        // Obrigação da futura anonimização/exclusão de conta: `Text = NULL` nas mensagens do titular e apagar os
        // `ConversationReadStates` e `UserBlocks` dele; as evidências de `UserReports` são retidas (ver DATA.md).
        modelBuilder.Entity<Conversation>().HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.UserLowId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Conversation>().HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.UserHighId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Conversation>().HasOne<ApplicationUser>().WithMany().HasForeignKey(c => c.CreatedById).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ConversationMessage>().HasOne<Conversation>().WithMany().HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ConversationMessage>().HasOne<ApplicationUser>().WithMany().HasForeignKey(m => m.AuthorId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ConversationReadState>().HasOne<Conversation>().WithMany().HasForeignKey(s => s.ConversationId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<ConversationReadState>().HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<UserBlock>().HasOne<ApplicationUser>().WithMany().HasForeignKey(b => b.BlockerId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<UserBlock>().HasOne<ApplicationUser>().WithMany().HasForeignKey(b => b.BlockedId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<UserReport>().HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.ReporterId).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<UserReport>().HasOne<ApplicationUser>().WithMany().HasForeignKey(r => r.ReportedUserId).OnDelete(DeleteBehavior.Restrict);

        // Assinatura do organizador (spec 0029, ADR 0033): Restrict (usuário anonimizado, nunca apagado). A futura
        // anonimização/exclusão de conta deve cancelar a assinatura no gateway antes (ver DATA.md).
        modelBuilder.Entity<OrganizerSubscription>().HasOne<ApplicationUser>().WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Restrict);
    }
}
