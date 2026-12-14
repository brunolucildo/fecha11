namespace Fecha11.Shared.Contracts.Users;

/// <summary>
/// Contrato público (ADR 0003/0037, spec 0034) para obter a URL pública da foto de perfil de vários
/// usuários de uma vez. Só existe em lote, para não convidar N+1. Implementado pelo módulo Users,
/// registrado em <c>AddUsersModule()</c>. Nunca expõe a chave do objeto nem o id do usuário na URL.
/// </summary>
public interface IUserPhotoLookup
{
    /// <summary>
    /// Devolve uma entrada por id distinto informado; o valor é <c>null</c> quando o usuário não tem
    /// foto, não tem perfil ou não existe (ou quando não há storage configurado).
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string?>> GetPhotoUrlsAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken);
}
