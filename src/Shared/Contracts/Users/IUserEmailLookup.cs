namespace Fecha11.Shared.Contracts.Users;

/// <summary>
/// Contrato público (ADR 0003/0008, spec 0019) para o módulo Notifications
/// obter o endereço de e-mail de entrega de um usuário, sem referenciar o
/// módulo Identity. Implementado pelo Identity, registrado em
/// <c>AddIdentityModule()</c>. O endereço é PII: nunca deve ser logado nem
/// persistido fora do Identity.
/// </summary>
public interface IUserEmailLookup
{
    /// <summary>
    /// Versão em lote (uma consulta): uma entrada por id informado; o valor é
    /// <c>null</c> quando o usuário não existe, não tem e-mail ou o e-mail não
    /// está confirmado (não entregável).
    /// </summary>
    Task<IReadOnlyDictionary<Guid, string?>> GetDeliverableEmailsAsync(
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken);
}
