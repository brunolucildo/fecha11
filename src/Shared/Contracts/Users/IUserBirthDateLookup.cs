namespace Fecha11.Shared.Contracts.Users;

/// <summary>
/// Contrato público (ADR 0003/0008) usado pelo módulo Reservations para obter
/// a data de nascimento de um usuário (faixa etária da partida, spec 0010,
/// R3), sem referenciar a entidade <c>UserProfile</c>. A data nunca deve ser
/// logada nem devolvida em respostas. Implementado por Users.
/// </summary>
public interface IUserBirthDateLookup
{
    /// <summary>Devolve a data de nascimento, ou <c>null</c> quando não há perfil ou ela não foi informada.</summary>
    Task<DateOnly?> GetBirthDateAsync(Guid userId, CancellationToken cancellationToken);
}
