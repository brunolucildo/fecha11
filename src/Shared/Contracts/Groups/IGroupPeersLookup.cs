namespace Fecha11.Shared.Contracts.Groups;

/// <summary>
/// Contrato público (ADR 0003/0028, spec 0025): quem divide algum grupo com o usuário, para o filtro "minha
/// turma" da listagem de partidas (módulo Matches). Implementado por Groups.
/// </summary>
public interface IGroupPeersLookup
{
    /// <summary>
    /// Ids dos membros confirmados que dividem ao menos um grupo (confirmado) com <paramref name="userId"/>,
    /// sem o próprio usuário. Uma consulta, sem rastreamento.
    /// </summary>
    Task<IReadOnlySet<Guid>> GetPeerIdsAsync(Guid userId, CancellationToken cancellationToken);
}
