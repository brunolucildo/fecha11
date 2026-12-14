namespace Fecha11.Shared.Contracts.Matches;

/// <summary>
/// Resumo de uma ocorrência para listagens do usuário (spec 0012). Sem
/// endereço, coordenadas nem dados de terceiros.
/// </summary>
/// <param name="MatchStatus">Status da partida (<c>Active</c> ou <c>Cancelled</c>), como texto.</param>
/// <param name="OccurrenceStatus">Status da ocorrência (<c>Active</c> ou <c>Cancelled</c>), como texto.</param>
/// <param name="ConfirmedCount">Reservas confirmadas (inclui o organizador).</param>
/// <param name="ExternalConfirmedCount">Vagas externas pré-preenchidas (spec 0033); consomem vaga junto com <paramref name="ConfirmedCount"/>.</param>
/// <param name="OrganizerId">Organizador da partida; uso interno entre módulos, nunca serializado em resposta HTTP.</param>
/// <param name="EndsAt">Término da ocorrência (spec 0021: libera a avaliação).</param>
public sealed record OccurrenceSummary(
    Guid MatchId,
    string Name,
    string SportCategoryId,
    DateTimeOffset StartsAt,
    string City,
    string State,
    string MatchStatus,
    string OccurrenceStatus,
    int TotalCapacity,
    int ConfirmedCount,
    Guid OrganizerId,
    DateTimeOffset EndsAt,
    int ExternalConfirmedCount = 0);
