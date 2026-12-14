using Fecha11.Shared.Contracts.Groups;
using Fecha11.Shared.Contracts.Reviews;
using Fecha11.Shared.Contracts.Subscriptions;
using Fecha11.Modules.Matches.Domain;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Parâmetros de entrada de <see cref="ListMatchesUseCase.ExecuteAsync"/>, já
/// normalizados pelo controller (plano 0008, fatias 1a/1b — "Binding e
/// normalização", regra única: tudo chega como <c>string?</c> na Presentation
/// e é parseado manualmente, nunca <c>400</c> para valor inválido).
/// <c>Latitude</c>/<c>Longitude</c> já chegam pareados pelo controller: se só
/// um dos dois for válido, os dois viram <c>null</c> (localização
/// desconhecida, tudo-ou-nada — diferente de <c>MinAge</c>/<c>MaxAge</c>, onde
/// um sozinho ainda é um filtro válido). <c>RadiusKm</c> já chega validado
/// contra <c>{5,10,20,30,50}</c> ou <c>null</c> — o default de 10 km quando a
/// localização é conhecida é aplicado aqui, não no controller.
/// </summary>
public sealed record ListMatchesInput(
    int Page,
    int PageSize,
    double? Latitude,
    double? Longitude,
    int? RadiusKm,
    IReadOnlyList<string>? SportCategoryIds,
    IReadOnlyList<string>? CompetitionLevelIds,
    int? MinAge,
    int? MaxAge,
    bool? IsFree,
    bool? HasAvailableSlots,
    DateOnly? StartsOnDate,
    DayOfWeek? DayOfWeek,
    MatchTimeOfDay? TimeOfDay,
    MatchSortOrder SortBy,
    Guid CallerUserId = default,
    bool FromMyGroups = false);

/// <summary>
/// Janelas fixas de horário local (fuso America/São Paulo, offset fixo
/// -03:00 — ver <see cref="ListMatchesUseCase"/>), usadas pelo filtro
/// <c>timeOfDay</c> (R10, spec 0008): <c>Manha</c> = hora local <c>[5,12)</c>,
/// <c>Tarde</c> = <c>[12,18)</c>, <c>Noite</c> = <c>&gt;= 18 OU &lt; 5</c>
/// (cruza a meia-noite — uma ocorrência às 01:00 de sábado, hora local, é
/// "sábado" + "Noite", nunca "sexta à noite"; documentado, não é bug). Enum
/// local ao módulo Matches: reusar <c>Users.TimeOfDay</c> exigiria uma
/// referência cross-module proibida (plano 0008, "Decisões").
/// </summary>
public enum MatchTimeOfDay { Manha, Tarde, Noite }

/// <summary>
/// Ordenações suportadas por R11 (spec 0008). <c>Distance</c> ordena por
/// <c>ST_Distance</c> real (PostGIS, fatia 1b) quando há localização de
/// referência conhecida (<c>lat</c>/<c>lng</c>); sem ela, é tratada
/// exatamente como <c>Soon</c> (R11, "nunca erro").
/// </summary>
public enum MatchSortOrder { Soon, Distance, Recent, Availability }

/// <summary>
/// Um item da listagem (R4, spec 0007) — registro de Application, nunca o DTO
/// de Presentation (<c>MatchListItemResponse</c>): o controller mapeia este
/// tipo para a resposta HTTP, mesma regra de camadas de
/// <see cref="CreateMatchUseCase"/>/<c>UpdateMatchUseCase</c> (Application não
/// depende de Presentation). Sem <c>CoverImageUrl</c> aqui de propósito — o
/// controller atribui <see cref="MatchCoverImage.FallbackUrl"/> ao montar a
/// resposta, mesmo padrão já usado em <c>MatchesController.ToResponse</c>.
/// </summary>
/// <param name="AvailableSlots">
/// Vagas reais (R9/R11, spec 0010): <c>TotalCapacity - ConfirmedCount - ExternalConfirmedCount</c>,
/// lido direto das colunas; reservas pendentes não consomem vaga.
/// </param>
/// <param name="DistanceKm">
/// Distância até a localização de referência (R4, spec 0008 — fatia 1b), em
/// quilômetros (<c>ST_Distance</c>, metros, convertido). <c>null</c> quando
/// não há localização de referência conhecida (R13). **Arredondada a 1 casa
/// decimal** (<c>MidpointRounding.AwayFromZero</c>, spec 0016, mesma regra de
/// <c>GetMatchDetailsUseCase</c>); a ordenação por distância usa o valor real
/// do banco, não este.
/// </param>
/// <param name="Latitude">
/// Latitude **aproximada** do local da partida (spec 0016, R1/R7, ADR 0022):
/// a coordenada armazenada arredondada a 2 casas decimais (≈ 1,1 km). Nunca a
/// coordenada real — só serve para posicionar o pin no mapa.
/// </param>
/// <param name="Longitude">Longitude aproximada, mesma regra de <paramref name="Latitude"/>.</param>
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
    int AvailableSlots,
    double? DistanceKm,
    double Latitude,
    double Longitude,
    MatchCoverImageSource CoverImageSource = MatchCoverImageSource.None,
    string? CoverImageKey = null,
    OrganizerRating? OrganizerRating = null,
    bool FromMyGroups = false,
    bool IsFeatured = false);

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
/// inteiras. Estendido pela spec 0008 (fatias 1a/1b): filtros não geográficos
/// e, nesta fatia, localização/raio/distância via PostGIS
/// (<c>MatchLocation.Coordinates</c>, <c>IsWithinDistance</c>/<c>Distance</c>).
/// </summary>
public sealed class ListMatchesUseCase(
    DbContext dbContext,
    TimeProvider timeProvider,
    IOrganizerRatingLookup organizerRatingLookup,
    IGroupPeersLookup groupPeersLookup,
    IOrganizerSubscriptionLookup subscriptionLookup)
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 50;

    /// <summary>
    /// Fuso fixo America/São Paulo, offset -03:00 (sem DST desde 2019; Brasil
    /// é o único país atendido, ADR 0004 "single-tenant" — plano, "Fuso
    /// horário e janelas de horário"). Usado para calcular o intervalo UTC de
    /// <c>startsOnDate</c> em C#.
    /// </summary>
    private static readonly TimeSpan SaoPauloOffset = TimeSpan.FromHours(-3);

    /// <summary>
    /// Mesmo offset de <see cref="SaoPauloOffset"/>, como <c>double</c> de
    /// horas, para uso em <c>DateTimeOffset.AddHours</c> dentro de expressões
    /// LINQ traduzidas para SQL (ver comentário em R10, dentro de
    /// <see cref="ExecuteAsync"/>, sobre por que não usamos
    /// <c>EF.Functions.AtTimeZone</c>).
    /// </summary>
    private const double SaoPauloOffsetHours = -3;

    public async Task<ListMatchesResult> ExecuteAsync(ListMatchesInput input, CancellationToken cancellationToken)
    {
        // Normalização aqui, não no controller (plano, "Abordagem" #2): rota
        // de leitura sem efeito colateral — page/pageSize inválidos nunca
        // viram 400, só são ajustados para o default/teto (R2).
        var page = input.Page < 1 ? 1 : input.Page;
        var pageSize = input.PageSize < 1 ? DefaultPageSize : Math.Min(input.PageSize, MaxPageSize);

        var now = timeProvider.GetUtcNow();

        // R1–R4/R13 — localização conhecida = AMBOS lat/lng presentes (o
        // controller já pareia os dois: um sozinho vira null para os dois,
        // diferente de MinAge/MaxAge — plano 0008, fatia 1b, "tudo-ou-nada").
        // Point usa X = longitude, Y = latitude — ordem importa (mesma regra
        // de CreateMatchUseCase).
        Point? referencePoint = input.Latitude is { } latitude && input.Longitude is { } longitude
            ? new Point(x: longitude, y: latitude) { SRID = 4326 }
            : null;

        // Raio default (10 km) só se aplica quando a localização é conhecida
        // — RadiusKm já chega validado contra {5,10,20,30,50} ou null pelo
        // controller (plano, "Localização e raio").
        var radiusMeters = (input.RadiusKm is 5 or 10 or 20 or 30 or 50 ? input.RadiusKm!.Value : 10) * 1000.0;

        var query = dbContext.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(occurrence => occurrence.StartsAt > now
                && occurrence.Status == MatchOccurrenceStatus.Active)
            .Join(
                dbContext.Set<Match>().AsNoTracking().Where(match => match.Status == MatchStatus.Active),
                occurrence => occurrence.MatchId,
                match => match.Id,
                (occurrence, match) => new { occurrence, match })
            .Join(
                dbContext.Set<MatchLocation>().AsNoTracking(),
                x => x.match.Id,
                location => location.Id,
                (x, location) => new { x.occurrence, x.match, location });

        // R3 — raio: nunca `.Distance(...) <= raio` (não usa o índice GiST
        // sobre MatchLocation.Coordinates) — `IsWithinDistance` traduz para
        // `ST_DWithin`, que usa o índice.
        if (referencePoint is not null)
        {
            query = query.Where(x => x.location.Coordinates.IsWithinDistance(referencePoint, radiusMeters));
        }

        // R5/R6 — lista (OU dentro da dimensão): um valor desconhecido/inválido
        // na lista simplesmente não bate com nenhum SportCategoryId/CompetitionLevelId
        // existente, então é ignorado sozinho pelo IN gerado pelo Contains, sem
        // precisar validar contra o seed antes (plano, passo 1).
        if (input.SportCategoryIds is { Count: > 0 })
        {
            query = query.Where(x => input.SportCategoryIds.Contains(x.match.SportCategoryId));
        }

        if (input.CompetitionLevelIds is { Count: > 0 })
        {
            query = query.Where(x => input.CompetitionLevelIds.Contains(x.match.CompetitionLevelId));
        }

        // R7 — sobreposição de faixa etária, tratando null em Match.MinAge/MaxAge
        // como "sem limite". O controller já garante que, se só um de
        // MinAge/MaxAge veio, o outro foi normalizado para o limite aberto
        // (0 ou 120) antes de chegar aqui — só aplicamos a cláusula quando pelo
        // menos um dos dois não é nulo.
        if (input.MinAge is not null || input.MaxAge is not null)
        {
            query = query.Where(x => (x.match.MaxAge == null || x.match.MaxAge >= input.MinAge)
                && (x.match.MinAge == null || x.match.MinAge <= input.MaxAge));
        }

        // R8 — "só gratuitas": ausente/qualquer valor diferente de true (já
        // normalizado pelo controller) não filtra.
        if (input.IsFree == true)
        {
            query = query.Where(x => x.match.IsFree);
        }

        // R9 — "com vaga": vagas reais (TotalCapacity - ConfirmedCount > 0,
        // spec 0010 R11); partida lotada fica fora.
        if (input.HasAvailableSlots == true)
        {
            query = query.Where(x => x.occurrence.ConfirmedCount + x.occurrence.ExternalConfirmedCount < x.occurrence.TotalCapacity);
        }

        // R10 — data/dia da semana/horário, fuso fixo America/São Paulo
        // (-03:00, sem DST desde 2019 — plano, "Fuso horário e janelas de
        // horário"). StartsOnDate é calculado em C# como um intervalo UTC
        // (traduzível pelo EF e usa o índice por StartsAt desta fatia).
        //
        // Desvio documentado em relação ao plano: o plano pedia
        // `EF.Functions.AtTimeZone(occurrence.StartsAt, "America/Sao_Paulo")`
        // para dayOfWeek/timeOfDay, mas essa extensão não existe na API
        // pública de `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.0 (checado
        // por reflexão no pacote restaurado — só existe uma fábrica interna
        // de mesmo nome, não exposta como `EF.Functions.*`). Em vez disso,
        // como o offset é fixo (sem DST), deslocamos o instante em UTC por
        // esse offset (`AddHours(-3)`, traduzível como soma de intervalo) e
        // só então lemos `.Hour`/`.DayOfWeek` — o provider Npgsql já
        // normaliza esses acessos de membro para UTC internamente
        // (independente do `TimeZone` de sessão do Postgres), então o
        // resultado é o mesmo horário/dia de calendário que `AT TIME ZONE
        // 'America/Sao_Paulo'` daria, de forma igualmente determinística.
        if (input.StartsOnDate is { } startsOnDate)
        {
            // Npgsql 10.0.0 recusa em runtime qualquer DateTimeOffset com
            // Offset != 0 como parâmetro contra uma coluna timestamptz
            // ("Cannot write DateTimeOffset with Offset=-03:00:00 to
            // PostgreSQL type 'timestamp with time zone', only offset 0 (UTC)
            // is supported."). O intervalo em si ([data 00:00 -03:00,
            // data+1 00:00 -03:00)) continua correto — só normalizamos a
            // representação para UTC (mesmo instante, Offset = 0) antes de
            // usar como parâmetro da query.
            var localMidnight = new DateTimeOffset(startsOnDate.ToDateTime(TimeOnly.MinValue), SaoPauloOffset).ToUniversalTime();
            var nextLocalMidnight = localMidnight.AddDays(1);

            query = query.Where(x => x.occurrence.StartsAt >= localMidnight && x.occurrence.StartsAt < nextLocalMidnight);
        }

        if (input.DayOfWeek is { } dayOfWeek)
        {
            query = query.Where(x => x.occurrence.StartsAt.AddHours(SaoPauloOffsetHours).DayOfWeek == dayOfWeek);
        }

        if (input.TimeOfDay is { } timeOfDay)
        {
            query = timeOfDay switch
            {
                MatchTimeOfDay.Manha => query.Where(x =>
                    x.occurrence.StartsAt.AddHours(SaoPauloOffsetHours).Hour >= 5
                    && x.occurrence.StartsAt.AddHours(SaoPauloOffsetHours).Hour < 12),
                MatchTimeOfDay.Tarde => query.Where(x =>
                    x.occurrence.StartsAt.AddHours(SaoPauloOffsetHours).Hour >= 12
                    && x.occurrence.StartsAt.AddHours(SaoPauloOffsetHours).Hour < 18),
                // Noite cruza a meia-noite: hora local >= 18 OU < 5 (ex. 01:00
                // de sábado, hora local, conta como "sábado" + "Noite", não
                // "sexta à noite" — documentado no plano, não é bug).
                _ => query.Where(x =>
                    x.occurrence.StartsAt.AddHours(SaoPauloOffsetHours).Hour >= 18
                    || x.occurrence.StartsAt.AddHours(SaoPauloOffsetHours).Hour < 5),
            };
        }

        // Spec 0025 (R4): "minha turma" = organizadores que dividem um grupo (confirmado) com o chamador. Uma
        // consulta de pares por chamada; lista vazia responde vazio sem consultar as partidas. O filtro entra antes
        // do CountAsync e da paginação.
        IReadOnlySet<Guid> peers = input.CallerUserId == default
            ? new HashSet<Guid>()
            : await groupPeersLookup.GetPeerIdsAsync(input.CallerUserId, cancellationToken);

        if (input.FromMyGroups)
        {
            if (peers.Count == 0)
            {
                return new ListMatchesResult([], page, pageSize, 0, false);
            }

            var peerIds = peers.ToList();
            query = query.Where(x => peerIds.Contains(x.match.OrganizerId));
        }

        var totalCount = await query.CountAsync(cancellationToken);

        // Spec 0029 (R4/R7/A10): organizadores com assinatura vigente vêm primeiro DENTRO da ordenação escolhida
        // (a escolha do usuário continua valendo entre os destacados e entre os demais). Lista vazia (cobrança
        // desligada ou ninguém assina) não altera nada: nem a consulta nem a contagem.
        var featuredIds = (await subscriptionLookup.GetEntitledUserIdsAsync(cancellationToken)).ToList();
        var featured = featuredIds.Count > 0;

        // R11 — Soon (default); Recent, Availability (fatia 1a) e Distance
        // (fatia 1b, só com localização conhecida) desempatam por
        // OccurrenceId. Distance sem localização conhecida cai em Soon (R11,
        // "nunca erro") — por isso o case abaixo só se aplica quando
        // referencePoint não é null; o `_` cobre Soon e Distance-sem-local.
        var orderedQuery = (input.SortBy, referencePoint) switch
        {
            (MatchSortOrder.Recent, _) => (featured ? query.OrderByDescending(x => featuredIds.Contains(x.match.OrganizerId)).ThenByDescending(x => x.match.CreatedAt) : query.OrderByDescending(x => x.match.CreatedAt))
                .ThenBy(x => x.occurrence.StartsAt)
                .ThenBy(x => x.occurrence.Id),
            (MatchSortOrder.Availability, _) => (featured ? query.OrderByDescending(x => featuredIds.Contains(x.match.OrganizerId)).ThenByDescending(x => x.occurrence.TotalCapacity - x.occurrence.ConfirmedCount - x.occurrence.ExternalConfirmedCount) : query.OrderByDescending(x => x.occurrence.TotalCapacity - x.occurrence.ConfirmedCount - x.occurrence.ExternalConfirmedCount))
                .ThenBy(x => x.occurrence.StartsAt)
                .ThenBy(x => x.occurrence.Id),
            (MatchSortOrder.Distance, not null) => (featured ? query.OrderByDescending(x => featuredIds.Contains(x.match.OrganizerId)).ThenBy(x => x.location.Coordinates.Distance(referencePoint)) : query.OrderBy(x => x.location.Coordinates.Distance(referencePoint)))
                .ThenBy(x => x.occurrence.StartsAt)
                .ThenBy(x => x.occurrence.Id),
            _ => (featured ? query.OrderByDescending(x => featuredIds.Contains(x.match.OrganizerId)).ThenBy(x => x.occurrence.StartsAt) : query.OrderBy(x => x.occurrence.StartsAt))
                .ThenBy(x => x.occurrence.Id),
        };

        var pagedQuery = orderedQuery
            .Skip((page - 1) * pageSize)
            .Take(pageSize);

        // R4 — DistanceKm (ST_Distance, metros ÷ 1000) só é computado via
        // PostGIS quando há localização de referência conhecida; sem ela, o
        // campo é projetado como null diretamente (sem gerar ST_Distance com
        // parâmetro nulo no SQL).
        //
        // Spec 0016 (R7): a consulta projeta a distância crua e o próprio
        // `Point` da coordenada (`ST_Y`/`ST_X` não existem para `geography`, e
        // `Math.Round(double, int, MidpointRounding)` dentro da projeção do EF
        // não é traduzido de forma confiável). O arredondamento acontece em
        // memória, depois de materializar, como em `GetMatchDetailsUseCase`; a
        // coordenada exata nunca sai do use case. A ordenação acima continua
        // pelo `ST_Distance` real, nunca pelo valor arredondado.
        var rows = referencePoint is not null
            ? await pagedQuery
                .Select(x => new RawListItem(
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
                    x.occurrence.TotalCapacity - x.occurrence.ConfirmedCount - x.occurrence.ExternalConfirmedCount,
                    x.location.Coordinates.Distance(referencePoint) / 1000.0,
                    x.location.Coordinates,
                    x.match.CoverImageSource,
                    x.match.CoverImageKey,
                    x.match.OrganizerId))
                .ToListAsync(cancellationToken)
            : await pagedQuery
                .Select(x => new RawListItem(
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
                    x.occurrence.TotalCapacity - x.occurrence.ConfirmedCount - x.occurrence.ExternalConfirmedCount,
                    (double?)null,
                    x.location.Coordinates,
                    x.match.CoverImageSource,
                    x.match.CoverImageKey,
                    x.match.OrganizerId))
                .ToListAsync(cancellationToken);

        // Spec 0021: nota agregada do organizador (uma consulta em lote; o OrganizerId nunca sai do use case).
        var ratings = await organizerRatingLookup.GetAsync(
            rows.Select(r => r.OrganizerId).Distinct().ToList(),
            cancellationToken);
        var featuredSet = featuredIds.ToHashSet();
        var items = rows.Select(r => ToItem(r, ratings, peers.Contains(r.OrganizerId), featuredSet.Contains(r.OrganizerId))).ToList();

        var hasNextPage = (long)page * pageSize < totalCount;

        return new ListMatchesResult(items, page, pageSize, totalCount, hasNextPage);
    }

    /// <summary>Casas decimais da coordenada exposta (spec 0016, B1: ≈ 1,1 km).</summary>
    internal const int CoordinateDecimals = 2;

    /// <summary>Casas decimais da distância exposta (mesma regra do detalhe da partida).</summary>
    internal const int DistanceDecimals = 1;

    /// <summary>Linha crua materializada do banco, antes do arredondamento (nunca sai do use case).</summary>
    private sealed record RawListItem(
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
        int AvailableSlots,
        double? DistanceKm,
        Point Coordinates,
        MatchCoverImageSource CoverImageSource,
        string? CoverImageKey,
        Guid OrganizerId);

    private static MatchListItem ToItem(RawListItem row, IReadOnlyDictionary<Guid, OrganizerRating> ratings, bool fromMyGroups, bool isFeatured) => new(
        row.MatchId,
        row.OccurrenceId,
        row.Name,
        row.SportCategoryId,
        row.CompetitionLevelId,
        row.StartsAt,
        row.EndsAt,
        row.IsFree,
        row.PricePerParticipant,
        row.TotalCapacity,
        row.AvailableSlots,
        row.DistanceKm is { } distance ? Round(distance, DistanceDecimals) : null,
        Round(row.Coordinates.Y, CoordinateDecimals),
        Round(row.Coordinates.X, CoordinateDecimals),
        row.CoverImageSource,
        row.CoverImageKey,
        ratings.TryGetValue(row.OrganizerId, out var rating) ? rating : null,
        fromMyGroups,
        isFeatured);

    /// <summary>
    /// <c>AwayFromZero</c>, como em <c>GetMatchDetailsUseCase</c>; normaliza o
    /// zero negativo (<c>-0</c> serializaria como <c>-0</c> no JSON).
    /// </summary>
    private static double Round(double value, int decimals)
    {
        var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
        return rounded == 0 ? 0 : rounded;
    }
}
