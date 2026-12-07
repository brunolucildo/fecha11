namespace Fecha11.Shared.Contracts.Users;

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Matches para obter o
/// nome de exibição público de um usuário (ex. "Rafa M."), sem referenciar a
/// entidade <c>UserProfile</c> nem o assembly do módulo Users diretamente.
/// Implementado pelo módulo Users, registrado em <c>AddUsersModule()</c>.
/// </summary>
public interface IUserDisplayNameLookup
{
    /// <summary>
    /// Devolve o nome de exibição formatado do usuário, ou <c>null</c> quando
    /// o usuário não tem perfil ou o nome está vazio/só espaços.
    /// </summary>
    Task<string?> GetDisplayNameAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Versão em lote (uma consulta): devolve uma entrada por id informado;
    /// o valor é <c>null</c> quando o usuário não tem perfil ou o nome está
    /// vazio/só espaços (mesma regra de <see cref="GetDisplayNameAsync"/>).
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string?>> GetDisplayNamesAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken);
}
