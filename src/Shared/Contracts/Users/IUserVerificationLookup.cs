namespace Fecha11.Shared.Contracts.Users;

/// <summary>
/// Contrato público (ADR 0003/0008): quais destes usuários têm o e-mail confirmado? Implementado por Identity;
/// devolve só os ids (o e-mail nunca sai do módulo).
/// </summary>
public interface IUserVerificationLookup
{
    Task<IReadOnlySet<Guid>> GetVerifiedAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);
}
