namespace Fecha11.Shared.Contracts.Matches;

/// <summary>
/// Visão de uma ocorrência para quem precisa decidir uma reserva (spec 0010),
/// sem expor tipos do módulo Matches (ADR 0003/0008).
/// </summary>
/// <param name="OrganizerId">Organizador da partida; uso interno entre módulos (spec 0011), nunca serializado em resposta HTTP.</param>
/// <param name="IsAutomaticApproval"><c>true</c> quando a partida aprova reservas automaticamente.</param>
/// <param name="MinAge">Idade mínima da partida; <c>null</c> sem limite.</param>
/// <param name="MaxAge">Idade máxima da partida; <c>null</c> sem limite.</param>
/// <param name="StartsAt">Início da ocorrência (UTC); a idade é calculada nessa data.</param>
/// <param name="IsOpen">Partida e ocorrência ativas e <paramref name="StartsAt"/> no futuro.</param>
/// <param name="TotalCapacity">Capacidade total da ocorrência.</param>
/// <param name="ConfirmedCount">Vagas já consumidas; lido sob a trava quando obtido por <c>LockOccurrenceAsync</c>.</param>
/// <param name="ExternalConfirmedCount">Vagas preenchidas por jogadores de fora do app (spec 0033); a ocorrência está lotada quando <c>ConfirmedCount + ExternalConfirmedCount &gt;= TotalCapacity</c>.</param>
/// <param name="IsFree"><c>true</c> quando a partida é gratuita (sem controle de pagamento, spec 0028).</param>
/// <param name="PricePerParticipant">Preço por participante; <c>null</c> em partida gratuita.</param>
/// <param name="IsCancelled">Partida ou ocorrência cancelada, independentemente da data (diferente de <paramref name="IsOpen"/>, que também fecha ao começar).</param>
public sealed record OccurrenceInfo(
    Guid MatchId,
    Guid OccurrenceId,
    Guid OrganizerId,
    bool IsAutomaticApproval,
    int? MinAge,
    int? MaxAge,
    DateTimeOffset StartsAt,
    bool IsOpen,
    int TotalCapacity,
    int ConfirmedCount,
    int ExternalConfirmedCount,
    bool IsFree,
    decimal? PricePerParticipant,
    bool IsCancelled);
