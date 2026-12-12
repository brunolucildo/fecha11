namespace Fecha11.Shared.Contracts.Achievements;

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Notifications para resolver o nome de um emblema na
/// leitura (a notificação guarda só o <c>badgeId</c>; spec 0023). Implementado por Achievements.
/// </summary>
public interface IBadgeCatalogLookup
{
    /// <summary>Nome do emblema; <c>null</c> quando o id não existe no catálogo.</summary>
    string? GetName(string badgeId);
}
