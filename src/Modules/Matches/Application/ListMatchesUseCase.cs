using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Matches.Application;

/// <summary>Parâmetros de entrada de <see cref="ListMatchesUseCase.ExecuteAsync"/>, antes de qualquer normalização.</summary>
public sealed record ListMatchesInput(int Page, int PageSize);

/// <summary>
/// Um item da listagem (R4, spec 0007) — registro de Application, nunca o DTO
/// de Presentation (<c>MatchListItemResponse</c>): o controller mapeia este
/// tipo para a resposta HTTP, mesma regra de camadas de
/// <see cref="CreateMatchUseCase"/>/<c>UpdateMatchUseCase</c> (Application não
/// depende de Presentation). Sem <c>CoverImageUrl</c> aqui de propósito — o
/// controller atribui <see cref="MatchCoverImage.FallbackUrl"/> ao montar a
/// resposta, mesmo padrão já usado em <c>MatchesController.ToResponse</c>.
/// </summary>
public sealed record MatchListItem(
    Guid MatchId,
    Guid OccurrenceId,
    string Name,
    string SportCategoryId,
    string CompetitionLevelId,
    DateTimeOffset StartsAt,
    DateTimeOffset EndsAt,
    bool IsFree,
    decimal? PricePerParticipant,
    int TotalCapacity,
    int AvailableSlots)
{
    /// <summary>
    /// Hoje sempre igual a <see cref="TotalCapacity"/> (spec 0007, "Fora do
    /// escopo"): ainda não existe domínio de reservas confirmadas. Valor
    /// temporário — será recalculado a partir de reservas confirmadas quando
    /// a spec 0010 existir. Não confundir com o valor final.
    /// </summary>
    public int AvailableSlots { get; } = AvailableSlots;
}

/// <summary>
/// Resultado paginado de <see cref="ListMatchesUseCase.ExecuteAsync"/> (R2).
/// <see cref="TotalCount"/> é a contagem do conjunto filtrado inteiro, não só
/// da página atual.
/// </summary>
public sealed record ListMatchesResult(
    IReadOnlyList<MatchListItem> Items,
    int Page,
    int PageSize,
    int TotalCount,
    bool HasNextPage);

/// <summary>
/// Caso de uso de listagem de ocorrências futuras e ativas (R1–R5, spec 0007,
/// fatia 1). Filtra <c>StartsAt &gt; now</c> (<see cref="TimeProvider"/>,
/// nunca <c>DateTimeOffset.UtcNow</c> direto, para o teste poder controlar o
/// relógio — mesmo padrão de <see cref="CreateMatchUseCase"/>) e
/// <c>MatchOccurrence.Status</c>/<c>Match.Status</c> ativos; ordena por
/// <c>StartsAt</c> crescente com desempate por <c>OccurrenceId</c> crescente
/// (R3 — sem ele, duas ocorrências com o mesmo horário podem duplicar ou pular
/// entre páginas sob offset/limit). Projeta direto (<c>Select</c>, sem
/// tracking) para <see cref="MatchListItem"/>, sem carregar as entidades
/// inteiras.
/// </summary>
public sealed class ListMatchesUseCase(DbContext dbContext, TimeProvider timeProvider)
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 50;

    public async Task<ListMatchesResult> ExecuteAsync(ListMatchesInput input, CancellationToken cancellationToken)
    {
        // Normalização aqui, não no controller (plano, "Abordagem" #2): rota
        // de leitura sem efeito colateral — page/pageSize inválidos nunca
        // viram 400, só são ajustados para o default/teto (R2).
        var page = input.Page < 1 ? 1 : input.Page;
        var pageSize = input.PageSize < 1 ? DefaultPageSize : Math.Min(input.PageSize, MaxPageSize);

        var now = timeProvider.GetUtcNow();

        var query = dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(occurrence => occurrence.StartsAt > now
                && occurrence.Status == MatchOccurrenceStatus.Active)
            .Join(
                dbContext.Set<Match>().AsNoTracking().Where(match => match.Status == MatchStatus.Active),
                occurrence => occurrence.MatchId,
                match => match.Id,
                (occurrence, match) => new { occurrence, match });

        var totalCount = await query.CountAsync(cancellationToken);

        var items = await query
            .OrderBy(x => x.occurrence.StartsAt)
            .ThenBy(x => x.occurrence.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(x => new MatchListItem(
                x.match.Id,
                x.occurrence.Id,
                x.match.Name,
                x.match.SportCategoryId,
                x.match.CompetitionLevelId,
                x.occurrence.StartsAt,
                x.occurrence.EndsAt,
                x.match.IsFree,
                x.match.PricePerParticipant,
                x.occurrence.TotalCapacity,
                x.occurrence.TotalCapacity))
            .ToListAsync(cancellationToken);

        var hasNextPage = (long)page * pageSize < totalCount;

        return new ListMatchesResult(items, page, pageSize, totalCount, hasNextPage);
    }
}
