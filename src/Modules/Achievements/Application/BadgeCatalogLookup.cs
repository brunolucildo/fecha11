using Fecha11.Modules.Achievements.Domain;
using Fecha11.Shared.Contracts.Achievements;

namespace Fecha11.Modules.Achievements.Application;

/// <summary>Implementação de <see cref="IBadgeCatalogLookup"/> (spec 0023) sobre o catálogo em código.</summary>
public sealed class BadgeCatalogLookup : IBadgeCatalogLookup
{
    public string? GetName(string badgeId) => BadgeCatalog.Find(badgeId)?.Name;
}
