namespace Fecha11.Shared.Contracts.Users;

/// <summary>
/// Contrato público (ADR 0003/0008): o usuário existe e ainda é consultável? Implementado por Identity.
/// Usuário inexistente (e, quando a anonimização existir, anonimizado) devolve <c>false</c>.
/// </summary>
public interface IUserExistenceLookup
{
    Task<bool> ExistsAsync(Guid userId, CancellationToken cancellationToken);
}
