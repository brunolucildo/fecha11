namespace Fecha11.Modules.Achievements.Domain;

/// <summary>Emblema desbloqueado por um usuário (spec 0023). Permanente: nunca é revogado nem duplicado.</summary>
public sealed class UserBadge
{
    public Guid Id { get; set; }

    /// <summary>FK lógica para <c>AspNetUsers.Id</c>, declarada só no host (<c>CrossModuleRelationships</c>).</summary>
    public Guid UserId { get; set; }

    /// <summary>Id estável do emblema no catálogo em código (<see cref="BadgeCatalog"/>).</summary>
    public required string BadgeId { get; set; }

    public DateTimeOffset UnlockedAt { get; set; }
}
