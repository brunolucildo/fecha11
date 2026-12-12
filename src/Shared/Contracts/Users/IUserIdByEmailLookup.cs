namespace Fecha11.Shared.Contracts.Users;

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Groups (spec 0024) para convidar por e-mail exato.
/// Implementado por Identity: só conta com e-mail confirmado, comparação normalizada exata (nunca parcial).
/// </summary>
public interface IUserIdByEmailLookup
{
    Task<Guid?> FindVerifiedIdAsync(string email, CancellationToken cancellationToken);
}
