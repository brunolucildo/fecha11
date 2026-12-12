namespace Fecha11.Shared.Contracts.Users;

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Groups (spec 0024) para convidar por nome completo exato.
/// Implementado por Users: igualdade exata do nome (sem diferenciar maiúsculas, diferenciando acentos), nunca
/// parcial. Devolve até <c>take</c> ids; a verificação de e-mail é feita por <see cref="IUserVerificationLookup"/>.
/// </summary>
public interface IUserIdsByFullNameLookup
{
    Task<IReadOnlyList<Guid>> FindIdsAsync(string fullName, int take, CancellationToken cancellationToken);
}
