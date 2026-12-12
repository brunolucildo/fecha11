namespace Fecha11.Shared.Contracts.Groups;

/// <summary>Membro confirmado de um grupo: <c>MemberId</c> é o id opaco exposto na API; <c>UserId</c> nunca sai do back-end.</summary>
public sealed record GroupMemberRef(Guid MemberId, Guid UserId);

/// <summary>
/// Contrato público (ADR 0003/0028, spec 0025): membros confirmados de um grupo para o convite de grupo a uma
/// partida (módulo Reservations). Implementado por Groups, registrado em <c>AddGroupsModule()</c>.
/// </summary>
public interface IGroupMembersLookup
{
    /// <summary>
    /// Membros confirmados do grupo, sem o chamador, ou <c>null</c> quando o grupo não existe ou o chamador
    /// não é membro confirmado (mesma resposta, para não revelar a existência do grupo). Leitura sem
    /// rastreamento e sem trava.
    /// </summary>
    Task<IReadOnlyList<GroupMemberRef>?> GetInvitableMembersAsync(Guid groupId, Guid callerUserId, CancellationToken cancellationToken);
}
