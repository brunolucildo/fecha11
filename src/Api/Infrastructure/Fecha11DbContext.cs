using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Achievements.Domain;
using Fecha11.Modules.Chat.Domain;
using Fecha11.Modules.Groups.Domain;
using Fecha11.Modules.Messages.Domain;
using Fecha11.Modules.Subscriptions.Domain;
using Fecha11.Modules.Reviews.Domain;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Modules.Users.Domain;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Api.Infrastructure;

/// <summary>
/// Único <see cref="DbContext"/>/única migration history do projeto (ADR
/// 0008). Herda <see cref="IdentityUserContext{TUser, TKey}"/> (tabelas do
/// Identity, sem Roles — <c>.docs/BUSINESS.md</c> não usa papel fixo) e
/// implementa <see cref="IDataProtectionKeyContext"/> (chaves de Data
/// Protection persistidas no Postgres, não no filesystem efêmero do Render).
///
/// Cada módulo define suas próprias entidades e
/// <c>IEntityTypeConfiguration&lt;T&gt;</c> na sua própria pasta
/// <c>Infrastructure/</c>; só o host conhece todos os módulos e aplica as
/// configurações de cada um via <c>ApplyConfigurationsFromAssembly</c>.
/// Integridade referencial entre entidades de módulos diferentes é declarada
/// só aqui, pelo host, nunca dentro de um módulo (ver
/// <see cref="CrossModuleRelationships"/>).
/// </summary>
public sealed class Fecha11DbContext(DbContextOptions<Fecha11DbContext> options)
    : IdentityUserContext<ApplicationUser, Guid>(options), IDataProtectionKeyContext
{
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasPostgresExtension("postgis");

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ApplicationUser).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(UserProfile).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(Match).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(MatchReservation).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(Notification).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(Review).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(UserBadge).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(Group).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ChatMessage).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(Conversation).Assembly);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OrganizerSubscription).Assembly);

        CrossModuleRelationships.Configure(modelBuilder);
    }
}
