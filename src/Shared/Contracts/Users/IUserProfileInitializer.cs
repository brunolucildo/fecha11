namespace Fecha11.Shared.Contracts.Users;

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Identity para criar o
/// perfil inicial de um usuário no módulo Users, sem referenciar a entidade
/// <c>UserProfile</c> nem o assembly do módulo Users diretamente.
/// Implementado pelo módulo Users, registrado em <c>AddUsersModule()</c>.
/// </summary>
public interface IUserProfileInitializer
{
    /// <summary>
    /// Cria o perfil inicial do usuário. Idempotente: não faz nada se um
    /// perfil para <paramref name="userId"/> já existir.
    /// </summary>
    Task CreateInitialProfileAsync(Guid userId, string fullName, CancellationToken cancellationToken);
}
