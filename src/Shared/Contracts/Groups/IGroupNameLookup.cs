namespace Fecha11.Shared.Contracts.Groups;

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Notifications para resolver o nome de um grupo na
/// leitura (a notificação guarda só o <c>groupId</c>; spec 0024). Implementado por Groups.
/// </summary>
public interface IGroupNameLookup
{
    /// <summary>Nome por id, em lote; ids de grupos que não existem mais ficam de fora do dicionário.</summary>
    Task<IReadOnlyDictionary<Guid, string>> GetNamesAsync(IReadOnlyCollection<Guid> groupIds, CancellationToken cancellationToken);
}
