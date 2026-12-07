using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Matches.Domain;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Fatia 1a da spec 0008 (<c>.plans/0008-location-discovery-filters-plan.md</c>):
/// filtros não geográficos e ordenações de <c>GET /api/v1/matches</c> contra
/// Postgres real. Cobre R5–R12 (exceto a parte geográfica), a ordenação
/// <c>soon</c>/<c>recent</c>/<c>availability</c> de R11 e a normalização de
/// parâmetros inválidos (nunca <c>400</c>).
///
/// Isolamento: cada teste usa um dia local próprio (<see cref="Day"/>, um
/// "slot" único por teste, em data futura distante) e consulta com
/// <c>startsOnDate</c>, então o resultado só contém as ocorrências do próprio
/// teste. Os testes que não podem usar <c>startsOnDate</c> (o próprio filtro
/// de data, ou parâmetros inválidos de data) varrem todas as páginas e
/// conferem por <c>OccurrenceId</c>. Fixtures são inseridas direto via
/// <see cref="Fecha11DbContext"/> (mesmo motivo de <c>MatchListingTests</c>:
/// <c>POST</c> rejeita data passada e não permite controlar <c>CreatedAt</c>).
/// Testes rodam em sequência (<c>xunit.runner.json</c>), sem escrita concorrente.
///
/// Vagas são reais desde a 0010 (R9/R11): <c>TotalCapacity - ConfirmedCount</c>.
/// As fixtures desta classe não gravam <c>ConfirmedCount</c> (fica 0), então
/// vagas = capacidade aqui; a exclusão de
/// partida lotada e a ordenação com confirmadas mistas são provadas em
/// <c>MatchReservedSlotsTests</c>.
/// </summary>
public sealed class MatchDiscoveryFiltersTests
{
    /// <summary>Base de datas futuras distantes; cada teste usa um slot próprio.</summary>
    private static readonly DateOnly DayBase = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(400);

    private static DateOnly Day(int slot) => DayBase.AddDays(slot);

    /// <summary>
    /// Horário local de São Paulo (-03:00 fixo, sem DST) convertido para UTC.
    /// Npgsql só grava <see cref="DateTimeOffset"/> com offset zero (timestamptz),
    /// então o instante é normalizado para UTC antes de ir para o banco; a
    /// igualdade de instantes continua valendo para as asserções.
    /// </summary>
    private static DateTimeOffset AtLocal(DateOnly day, int hour, int minute = 0) =>
        new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.FromHours(-3)).ToUniversalTime();

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static DateOnly NextOnOrAfter(DayOfWeek dayOfWeek, DateOnly from)
    {
        var day = from;
        while (day.DayOfWeek != dayOfWeek)
        {
            day = day.AddDays(1);
        }

        return day;
    }

    // ---------------------------------------------------------------------
    // R5 — categoria esportiva: filtro isolado e lista (OU dentro da dimensão).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Sport_category_filter_keeps_only_the_selected_category()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-sport");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(1);

            var futsal = await InsertAsync(factory, userId, AtLocal(day, 10), sport: "Futsal");
            var society = await InsertAsync(factory, userId, AtLocal(day, 11), sport: "Society");
            var campo = await InsertAsync(factory, userId, AtLocal(day, 12), sport: "Campo");

            var ids = await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}&sportCategoryId=Futsal");

            Assert.Equal(new[] { futsal }, ids);
            Assert.DoesNotContain(society, ids);
            Assert.DoesNotContain(campo, ids);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Sport_category_list_with_two_values_is_OR_within_the_dimension()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-sport-list");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(2);

            var futsal = await InsertAsync(factory, userId, AtLocal(day, 10), sport: "Futsal");
            var society = await InsertAsync(factory, userId, AtLocal(day, 11), sport: "Society");
            var campo = await InsertAsync(factory, userId, AtLocal(day, 12), sport: "Campo");

            var ids = await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}&sportCategoryId=Futsal,Society");
            Assert.Equal(new[] { futsal, society }, ids);
            Assert.DoesNotContain(campo, ids);

            // Espaço ao redor da vírgula é aparado: mesmo resultado.
            var withSpaces = await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}&sportCategoryId=Futsal%2C%20Society");
            Assert.Equal(new[] { futsal, society }, withSpaces);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R6 — nível de competição: filtro isolado e lista (OU dentro da dimensão).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Competition_level_filter_single_and_list_are_applied()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-level");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(3);

            var recreativo = await InsertAsync(factory, userId, AtLocal(day, 10), level: "Recreativo");
            var rachao = await InsertAsync(factory, userId, AtLocal(day, 11), level: "Rachao");
            var campeonato = await InsertAsync(factory, userId, AtLocal(day, 12), level: "Campeonato");

            Assert.Equal(
                new[] { recreativo },
                await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}&competitionLevelId=Recreativo"));

            Assert.Equal(
                new[] { recreativo, rachao },
                await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}&competitionLevelId=Recreativo,Rachao"));

            var ids = await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}&competitionLevelId=Recreativo,Rachao");
            Assert.DoesNotContain(campeonato, ids);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R7 — faixa etária: sobreposição com [MinAge, MaxAge] (null = sem limite).
    // Fixtures do dia (ordem cronológica):
    //   F1 [18,30]  F2 [40,60]  F3 [null,null]  F4 [null,16]  F5 [50,null]
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Age_range_uses_overlap_and_treats_null_limits_as_open()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-age");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (f1, f2, f3, f4, f5) = await InsertAgeFixturesAsync(factory, userId, Day(4));
            var scope = $"startsOnDate={Iso(Day(4))}";

            Assert.Equal(new[] { f1, f2, f3 }, await CollectIdsAsync(client, token, $"{scope}&minAge=20&maxAge=45"));
            Assert.Equal(new[] { f1, f2, f3, f5 }, await CollectIdsAsync(client, token, $"{scope}&minAge=25"));
            Assert.Equal(new[] { f3, f4 }, await CollectIdsAsync(client, token, $"{scope}&maxAge=17"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // R7 — limites exatos da sobreposição (encostar conta como sobreposição).
    [Fact]
    public async Task Age_boundaries_touching_the_limit_count_as_overlap()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-age-edge");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (f1, f2, f3, f4, f5) = await InsertAgeFixturesAsync(factory, userId, Day(5));
            var scope = $"startsOnDate={Iso(Day(5))}";

            // F1 MaxAge = 30: minAge=30 encosta e conta; minAge=31 não.
            Assert.Equal(new[] { f1, f2, f3, f5 }, await CollectIdsAsync(client, token, $"{scope}&minAge=30"));
            Assert.Equal(new[] { f2, f3, f5 }, await CollectIdsAsync(client, token, $"{scope}&minAge=31"));

            // F1 MinAge = 18: maxAge=18 encosta e conta; maxAge=17 não.
            Assert.Equal(new[] { f1, f3, f4 }, await CollectIdsAsync(client, token, $"{scope}&maxAge=18"));
            Assert.Equal(new[] { f3, f4 }, await CollectIdsAsync(client, token, $"{scope}&maxAge=17"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // R7 — intervalo invertido ignora os dois; valor fora de [0,120] ignora só
    // o próprio parâmetro (o outro continua valendo, com o limite aberto).
    [Fact]
    public async Task Age_inverted_range_is_ignored_and_out_of_range_value_is_ignored_individually()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-age-norm");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (f1, f2, f3, f4, f5) = await InsertAgeFixturesAsync(factory, userId, Day(6));
            var scope = $"startsOnDate={Iso(Day(6))}";

            // Invertido (50 > 20): ambos ignorados -> todas as cinco.
            Assert.Equal(new[] { f1, f2, f3, f4, f5 }, await CollectIdsAsync(client, token, $"{scope}&minAge=50&maxAge=20"));

            // minAge=-1 inválido: só maxAge=20 vale -> [0,20].
            Assert.Equal(new[] { f1, f3, f4 }, await CollectIdsAsync(client, token, $"{scope}&minAge=-1&maxAge=20"));

            // maxAge=121 inválido: só minAge=25 vale -> [25,120].
            Assert.Equal(new[] { f1, f2, f3, f5 }, await CollectIdsAsync(client, token, $"{scope}&minAge=25&maxAge=121"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R8 — só gratuitas (isFree=true exato).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Is_free_filter_keeps_only_free_matches_when_true()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-free");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(7);

            var free1 = await InsertAsync(factory, userId, AtLocal(day, 10), isFree: true);
            var paid = await InsertAsync(factory, userId, AtLocal(day, 11), isFree: false);
            var free2 = await InsertAsync(factory, userId, AtLocal(day, 12), isFree: true);

            Assert.Equal(new[] { free1, free2 }, await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}&isFree=true"));
            Assert.Equal(new[] { free1, paid, free2 }, await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R9 — vagas disponíveis (vagas reais: TotalCapacity - ConfirmedCount > 0, ver nota da classe).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Has_available_slots_filter_excludes_zero_capacity_when_true()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-slots");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(8);

            var withSlots = await InsertAsync(factory, userId, AtLocal(day, 10), totalCapacity: 10);
            var noSlots = await InsertAsync(factory, userId, AtLocal(day, 11), totalCapacity: 0);

            Assert.Equal(new[] { withSlots }, await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}&hasAvailableSlots=true"));
            Assert.Equal(new[] { withSlots, noSlots }, await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R10 — startsOnDate usa o dia LOCAL (America/São Paulo), não o dia UTC.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Starts_on_date_uses_local_calendar_day_boundaries()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-date");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(9);

            var dayBefore = await InsertAsync(factory, userId, AtLocal(day.AddDays(-1), 23, 59));
            var dayStart = await InsertAsync(factory, userId, AtLocal(day, 0, 0));
            var dayEnd = await InsertAsync(factory, userId, AtLocal(day, 23, 59));
            var nextDayStart = await InsertAsync(factory, userId, AtLocal(day.AddDays(1), 0, 0));

            Assert.Equal(new[] { dayStart, dayEnd }, await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}"));
            Assert.Equal(new[] { nextDayStart }, await CollectIdsAsync(client, token, $"startsOnDate={Iso(day.AddDays(1))}"));
            Assert.Equal(new[] { dayBefore }, await CollectIdsAsync(client, token, $"startsOnDate={Iso(day.AddDays(-1))}"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R10 — dayOfWeek por nome exato; a ocorrência é do dia do slot.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Day_of_week_filter_matches_the_local_weekday()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-dow");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(10);
            var weekday = day.DayOfWeek;
            var otherWeekday = (DayOfWeek)(((int)weekday + 1) % 7);

            var occurrenceId = await InsertAsync(factory, userId, AtLocal(day, 10));

            Assert.Contains(occurrenceId, await CollectIdsAsync(client, token, $"dayOfWeek={weekday}"));
            Assert.DoesNotContain(occurrenceId, await CollectIdsAsync(client, token, $"dayOfWeek={otherWeekday}"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R10 — janelas de timeOfDay com os limites exatos (05h, 12h, 18h) e a
    // janela Noite que cruza a meia-noite (00:00, 04:59, 23:59 são Noite).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Time_of_day_windows_respect_exact_boundaries_and_wrap_midnight()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-tod");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(11);
            var scope = $"startsOnDate={Iso(day)}";

            var at = new Dictionary<(int Hour, int Minute), Guid>();
            foreach (var (hour, minute) in new[] { (0, 0), (4, 59), (5, 0), (11, 59), (12, 0), (17, 59), (18, 0), (23, 59) })
            {
                at[(hour, minute)] = await InsertAsync(factory, userId, AtLocal(day, hour, minute));
            }

            Assert.Equal(new[] { at[(5, 0)], at[(11, 59)] }, await CollectIdsAsync(client, token, $"{scope}&timeOfDay=Manha"));
            Assert.Equal(new[] { at[(12, 0)], at[(17, 59)] }, await CollectIdsAsync(client, token, $"{scope}&timeOfDay=Tarde"));
            Assert.Equal(
                new[] { at[(0, 0)], at[(4, 59)], at[(18, 0)], at[(23, 59)] },
                await CollectIdsAsync(client, token, $"{scope}&timeOfDay=Noite"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R10 — BORDA DE FUSO OBRIGATÓRIA (plano, "Fuso horário"): a ocorrência
    // às 22:00 de quarta (America/São Paulo, -03:00) é quinta 01:00 em UTC.
    // Deve casar com startsOnDate da quarta, dayOfWeek=Wednesday e Noite;
    // NÃO deve casar com startsOnDate da quinta nem dayOfWeek=Thursday (dia
    // UTC cru). Usa uma quarta-feira futura calculada, em vez de a data fixa
    // 2026-12-10 do plano, para o teste não virar bomba-relógio.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Timezone_edge_late_wednesday_local_is_thursday_utc_and_counts_as_wednesday_night()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-tz");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            var wednesday = NextOnOrAfter(DayOfWeek.Wednesday, Day(100));
            var thursday = wednesday.AddDays(1);
            var occurrenceAt = AtLocal(wednesday, 22);

            // Sanidade do fixture: 22:00 BRT de quarta == 01:00 UTC de quinta.
            Assert.Equal(new DateTimeOffset(thursday.ToDateTime(new TimeOnly(1, 0)), TimeSpan.Zero), occurrenceAt);

            var occurrenceId = await InsertAsync(factory, userId, occurrenceAt);

            Assert.Contains(occurrenceId, await CollectIdsAsync(client, token, $"startsOnDate={Iso(wednesday)}"));
            Assert.DoesNotContain(occurrenceId, await CollectIdsAsync(client, token, $"startsOnDate={Iso(thursday)}"));

            Assert.Contains(occurrenceId, await CollectIdsAsync(client, token, "dayOfWeek=Wednesday"));
            Assert.DoesNotContain(occurrenceId, await CollectIdsAsync(client, token, "dayOfWeek=Thursday"));

            Assert.Contains(occurrenceId, await CollectIdsAsync(client, token, $"startsOnDate={Iso(wednesday)}&timeOfDay=Noite"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // R10 — madrugada local conta como "dia anterior + Noite" (documentado no
    // plano, não é bug): sábado 01:00 local é sábado + Noite, nunca sexta à noite.
    [Fact]
    public async Task Early_morning_local_hours_count_as_that_day_and_as_noite()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-tz-sat");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);

            var saturday = NextOnOrAfter(DayOfWeek.Saturday, Day(101));
            var occurrenceId = await InsertAsync(factory, userId, AtLocal(saturday, 1));

            Assert.Contains(occurrenceId, await CollectIdsAsync(client, token, "dayOfWeek=Saturday"));
            Assert.DoesNotContain(occurrenceId, await CollectIdsAsync(client, token, "dayOfWeek=Friday"));
            Assert.Contains(occurrenceId, await CollectIdsAsync(client, token, "timeOfDay=Noite"));
            Assert.DoesNotContain(occurrenceId, await CollectIdsAsync(client, token, "timeOfDay=Manha"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R12 — combinação de filtros: E entre dimensões. Só G1 atende a todos.
    // G2 (categoria), G3 (paga), G4 (sem vaga), G5 (idade), G6 (manhã) falham
    // cada um em uma dimensão diferente.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Combined_filters_return_only_occurrences_that_satisfy_every_dimension()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-combo");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(12);

            var g6 = await InsertAsync(factory, userId, AtLocal(day, 10), sport: "Futsal", isFree: true, totalCapacity: 10, minAge: 18, maxAge: 25);
            var g1 = await InsertAsync(factory, userId, AtLocal(day, 20), sport: "Futsal", isFree: true, totalCapacity: 10, minAge: 18, maxAge: 25);
            await InsertAsync(factory, userId, AtLocal(day, 20, 30), sport: "Society", isFree: true, totalCapacity: 10, minAge: 18, maxAge: 25);
            await InsertAsync(factory, userId, AtLocal(day, 21), sport: "Futsal", isFree: false, price: 30m, totalCapacity: 10, minAge: 18, maxAge: 25);
            await InsertAsync(factory, userId, AtLocal(day, 21, 30), sport: "Futsal", isFree: true, totalCapacity: 0, minAge: 18, maxAge: 25);
            await InsertAsync(factory, userId, AtLocal(day, 22), sport: "Futsal", isFree: true, totalCapacity: 10, minAge: 40, maxAge: 50);

            var query = $"startsOnDate={Iso(day)}&sportCategoryId=Futsal&isFree=true&hasAvailableSlots=true"
                + $"&minAge=20&maxAge=30&timeOfDay=Noite&dayOfWeek={day.DayOfWeek}&sortBy=soon";

            Assert.Equal(new[] { g1 }, await CollectIdsAsync(client, token, query));
            Assert.DoesNotContain(g6, await CollectIdsAsync(client, token, query));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R11 — ordenações não geográficas.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Default_sort_and_sortBy_soon_order_by_startsAt_ascending()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-soon");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(13);

            // Inseridas fora de ordem de propósito.
            var third = await InsertAsync(factory, userId, AtLocal(day, 13));
            var first = await InsertAsync(factory, userId, AtLocal(day, 8));
            var second = await InsertAsync(factory, userId, AtLocal(day, 10));

            Assert.Equal(new[] { first, second, third }, await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}"));
            Assert.Equal(new[] { first, second, third }, await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}&sortBy=soon"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Recent_sort_orders_by_match_createdAt_descending()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-recent");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(14);
            var now = DateTimeOffset.UtcNow;

            // startsAt e createdAt em ordens diferentes, para que "recent" não
            // coincida com "soon".
            var oldest = await InsertAsync(factory, userId, AtLocal(day, 10), createdAt: now.AddHours(-3));
            var newest = await InsertAsync(factory, userId, AtLocal(day, 11), createdAt: now.AddHours(-1));
            var middle = await InsertAsync(factory, userId, AtLocal(day, 12), createdAt: now.AddHours(-2));

            Assert.Equal(
                new[] { newest, middle, oldest },
                await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}&sortBy=Recent"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // Ordenação por disponibilidade (vagas reais desc, desempate por StartsAt asc).
    // Aqui nenhuma partida tem confirmadas (ConfirmedCount = 0), então vagas e
    // capacidade coincidem em ordem; a ordem com confirmadas está em MatchReservedSlotsTests.
    [Fact]
    public async Task Availability_sort_orders_by_capacity_descending_then_startsAt()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-avail");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(15);

            var small = await InsertAsync(factory, userId, AtLocal(day, 10), totalCapacity: 10);
            var bigLater = await InsertAsync(factory, userId, AtLocal(day, 12), totalCapacity: 20);
            var bigEarlier = await InsertAsync(factory, userId, AtLocal(day, 11), totalCapacity: 20);
            var tiny = await InsertAsync(factory, userId, AtLocal(day, 13), totalCapacity: 5);

            Assert.Equal(
                new[] { bigEarlier, bigLater, small, tiny },
                await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}&sortBy=Availability"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // R11 — sem lat/lng (fatia 1a), distance cai em soon.
    [Fact]
    public async Task Distance_sort_without_location_falls_back_to_soon()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-dist");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(16);

            var third = await InsertAsync(factory, userId, AtLocal(day, 13));
            var first = await InsertAsync(factory, userId, AtLocal(day, 8));
            var second = await InsertAsync(factory, userId, AtLocal(day, 10));

            Assert.Equal(
                new[] { first, second, third },
                await CollectIdsAsync(client, token, $"startsOnDate={Iso(day)}&sortBy=distance"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Normalização: parâmetro inválido nunca vira 400; vira "ausente".
    // Fixtures NZ do dia Day(20): A (Futsal, grátis, cap 10, idade [50,60], 10:00,
    // criada há 2h) e B (Society, paga, cap 0, sem idade, 20:00, criada há 1h).
    // Esperado sem filtro: [A, B] (soon). Se algum parâmetro inválido fosse
    // aplicado, A ou B sairia (ou a ordem mudaria para recent: [B, A]).
    // ---------------------------------------------------------------------
    private const int NormalizationSlot = 20;

    private static async Task<(Guid A, Guid B)> InsertNormalizationFixturesAsync(MatchTestFactory factory, Guid userId)
    {
        var day = Day(NormalizationSlot);
        var now = DateTimeOffset.UtcNow;

        var a = await InsertAsync(
            factory, userId, AtLocal(day, 10),
            sport: "Futsal", level: "Recreativo", isFree: true, totalCapacity: 10,
            minAge: 50, maxAge: 60, createdAt: now.AddHours(-2));

        var b = await InsertAsync(
            factory, userId, AtLocal(day, 20),
            sport: "Society", level: "Rachao", isFree: false, totalCapacity: 0,
            createdAt: now.AddHours(-1));

        return (a, b);
    }

    [Theory]
    [InlineData("minAge=abc")]
    [InlineData("maxAge=abc")]
    [InlineData("minAge=-1")]
    [InlineData("maxAge=121")]
    [InlineData("minAge=121")]
    [InlineData("minAge=1.5")]
    [InlineData("minAge=")]
    [InlineData("maxAge=%20")]
    public async Task Invalid_age_values_are_treated_as_absent(string invalidQuery)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-norm-age");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (a, b) = await InsertNormalizationFixturesAsync(factory, userId);

            Assert.Equal(
                new[] { a, b },
                await CollectIdsAsync(client, token, $"startsOnDate={Iso(Day(NormalizationSlot))}&{invalidQuery}"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Theory]
    [InlineData("isFree=false")]
    [InlineData("isFree=1")]
    [InlineData("isFree=")]
    [InlineData("isFree=TRUE")]
    [InlineData("isFree=True")]
    [InlineData("hasAvailableSlots=false")]
    [InlineData("hasAvailableSlots=1")]
    [InlineData("hasAvailableSlots=")]
    [InlineData("hasAvailableSlots=yes")]
    public async Task Non_exact_true_boolean_values_are_treated_as_absent(string invalidQuery)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-norm-bool");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (a, b) = await InsertNormalizationFixturesAsync(factory, userId);

            Assert.Equal(
                new[] { a, b },
                await CollectIdsAsync(client, token, $"startsOnDate={Iso(Day(NormalizationSlot))}&{invalidQuery}"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Theory]
    [InlineData("dayOfWeek=funday")]
    [InlineData("dayOfWeek=")]
    [InlineData("dayOfWeek=Mon")]
    [InlineData("dayOfWeek=monday")]
    [InlineData("timeOfDay=manha")]
    [InlineData("timeOfDay=MANHA")]
    [InlineData("timeOfDay=Madrugada")]
    [InlineData("timeOfDay=")]
    [InlineData("sortBy=RECENT")]
    [InlineData("sortBy=bogus")]
    [InlineData("sortBy=")]
    public async Task Unknown_or_wrong_case_enum_names_are_treated_as_absent(string invalidQuery)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-norm-enum");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (a, b) = await InsertNormalizationFixturesAsync(factory, userId);

            Assert.Equal(
                new[] { a, b },
                await CollectIdsAsync(client, token, $"startsOnDate={Iso(Day(NormalizationSlot))}&{invalidQuery}"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // Enum nunca aceita valor numérico (regra do plano, "Binding e normalização").
    // Os valores numéricos cobrem os ordinais reais: DayOfWeek 0..6, MatchTimeOfDay
    // 0..2 (Manha=0, Tarde=1, Noite=2) e MatchSortOrder 0..3 (Soon=0, Distance=1,
    // Recent=2, Availability=3). Se algum fosse aceito, o resultado mudaria
    // (ex.: sortBy=2 traria [B, A] em vez de [A, B]). Todos devem ser ignorados.
    [Theory]
    [InlineData("dayOfWeek=0")]
    [InlineData("dayOfWeek=1")]
    [InlineData("dayOfWeek=2")]
    [InlineData("dayOfWeek=3")]
    [InlineData("dayOfWeek=4")]
    [InlineData("dayOfWeek=5")]
    [InlineData("dayOfWeek=6")]
    [InlineData("timeOfDay=0")]
    [InlineData("timeOfDay=1")]
    [InlineData("timeOfDay=2")]
    [InlineData("sortBy=0")]
    [InlineData("sortBy=1")]
    [InlineData("sortBy=2")]
    [InlineData("sortBy=3")]
    public async Task Numeric_enum_values_are_ignored_and_never_400(string invalidQuery)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-norm-num");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (a, b) = await InsertNormalizationFixturesAsync(factory, userId);

            Assert.Equal(
                new[] { a, b },
                await CollectIdsAsync(client, token, $"startsOnDate={Iso(Day(NormalizationSlot))}&{invalidQuery}"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // Regressão (D1 da revisão do Advisor): valor combinado por vírgula em enum
    // sem [Flags] não pode ser combinado por OU binário. "Monday,Tuesday" é 1|2=3
    // (Wednesday) e antes filtrava quarta-feira silenciosamente. Deve ser ausente.
    // Fixtures numa quarta e numa quinta, sem startsOnDate (a consulta varre todas
    // as páginas): se o filtro virasse Wednesday, a quinta sumiria.
    private const int WednesdayThursdaySlot = 103;

    private static async Task<(Guid Wednesday, Guid Thursday)> InsertWednesdayThursdayFixturesAsync(
        MatchTestFactory factory,
        Guid userId)
    {
        var wednesday = NextOnOrAfter(DayOfWeek.Wednesday, Day(WednesdayThursdaySlot));
        var wed = await InsertAsync(factory, userId, AtLocal(wednesday, 10));
        var thu = await InsertAsync(factory, userId, AtLocal(wednesday.AddDays(1), 10));
        return (wed, thu);
    }

    [Fact]
    public async Task Exact_day_of_week_name_still_filters_normally()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-dow-exact");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (wed, thu) = await InsertWednesdayThursdayFixturesAsync(factory, userId);

            var ids = await CollectIdsAsync(client, token, "dayOfWeek=Wednesday");
            Assert.Contains(wed, ids);
            Assert.DoesNotContain(thu, ids);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Theory]
    [InlineData("dayOfWeek=Monday,Tuesday")]
    [InlineData("dayOfWeek=Tuesday,Monday")]
    [InlineData("dayOfWeek=Monday%2CTuesday")]
    [InlineData("dayOfWeek=Monday,Wednesday")]
    public async Task Combined_comma_separated_day_of_week_is_treated_as_absent(string invalidQuery)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-norm-dow-combo");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (wed, thu) = await InsertWednesdayThursdayFixturesAsync(factory, userId);

            var ids = await CollectIdsAsync(client, token, invalidQuery);
            Assert.Contains(wed, ids);
            Assert.Contains(thu, ids);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // Sem trim implícito: espaço ao redor do nome torna o valor inválido ("ausente").
    // Se houvesse trim, "Wednesday" filtraria e a quinta sumiria.
    [Theory]
    [InlineData("dayOfWeek=%20Wednesday")]
    [InlineData("dayOfWeek=Wednesday%20")]
    [InlineData("dayOfWeek=Wednesday%20%20")]
    public async Task Day_of_week_with_surrounding_whitespace_is_treated_as_absent(string invalidQuery)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-norm-dow-space");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (wed, thu) = await InsertWednesdayThursdayFixturesAsync(factory, userId);

            var ids = await CollectIdsAsync(client, token, invalidQuery);
            Assert.Contains(wed, ids);
            Assert.Contains(thu, ids);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // Mesmo caso para sortBy. Com fixtures A (10:00, criada há 2h) e B (20:00,
    // criada há 1h): "Recent,Soon" é 2|0=2 = Recent e inverteria para [B, A];
    // o esperado é o default Soon, [A, B]. "Soon,Distance" (0|1=1 = Distance) cai
    // em soon de qualquer forma, então é só um caso de não-regressão.
    [Theory]
    [InlineData("sortBy=Recent,Soon")]
    [InlineData("sortBy=Soon,Recent")]
    [InlineData("sortBy=Soon,Distance")]
    [InlineData("sortBy=%20Recent")]
    [InlineData("sortBy=Recent%20")]
    public async Task Combined_or_padded_sortBy_falls_back_to_default_soon(string invalidQuery)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-norm-sort-combo");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (a, b) = await InsertNormalizationFixturesAsync(factory, userId);

            Assert.Equal(
                new[] { a, b },
                await CollectIdsAsync(client, token, $"startsOnDate={Iso(Day(NormalizationSlot))}&{invalidQuery}"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // startsOnDate inválido não tem como ser escopado pelo próprio parâmetro,
    // então compara com a listagem sem filtro (mesma primeira página e mesmo total).
    [Theory]
    [InlineData("startsOnDate=2026-12-9")]
    [InlineData("startsOnDate=09/12/2026")]
    [InlineData("startsOnDate=2026-02-30")]
    [InlineData("startsOnDate=abc")]
    [InlineData("startsOnDate=")]
    [InlineData("startsOnDate=2026-12-09T00:00")]
    public async Task Invalid_startsOnDate_is_ignored_and_never_400(string invalidQuery)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-norm-date");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            var candidate = await FirstPageAsync(client, token, $"?{invalidQuery}&page=1&pageSize=50");
            var baseline = await FirstPageAsync(client, token, "?page=1&pageSize=50");

            Assert.Equal(baseline.TotalCount, candidate.TotalCount);
            Assert.Equal(baseline.Ids, candidate.Ids);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // Um valor desconhecido dentro de uma lista é descartado individualmente:
    // não invalida os demais (plano, "Binding e normalização").
    [Fact]
    public async Task Unknown_list_value_mixed_with_valid_one_does_not_invalidate_the_valid_one()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-norm-mix");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (a, b) = await InsertNormalizationFixturesAsync(factory, userId);
            var scope = $"startsOnDate={Iso(Day(NormalizationSlot))}";

            Assert.Equal(new[] { a }, await CollectIdsAsync(client, token, $"{scope}&sportCategoryId=Inexistente,Futsal"));
            Assert.Equal(new[] { b }, await CollectIdsAsync(client, token, $"{scope}&competitionLevelId=Bogus,Rachao"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // Lista vazia após aparar (",", "%20") não tem valor nenhum: é tratada como
    // ausente, sem filtro, 200, todas as ocorrências do dia.
    [Theory]
    [InlineData("sportCategoryId=,")]
    [InlineData("sportCategoryId=%20")]
    public async Task Empty_list_value_is_treated_as_absent(string invalidQuery)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-norm-list");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (a, b) = await InsertNormalizationFixturesAsync(factory, userId);

            Assert.Equal(
                new[] { a, b },
                await CollectIdsAsync(client, token, $"startsOnDate={Iso(Day(NormalizationSlot))}&{invalidQuery}"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // Lista bem-formada cujos valores não existem no catálogo aplica o filtro
    // normalmente (IN com valores inexistentes): resultado vazio para essa
    // dimensão. Diferente de formato inválido (idade, bool, enum), que vira
    // "ausente" (decisão da sessão principal, plano 0008, "Binding e normalização").
    [Theory]
    [InlineData("sportCategoryId=Inexistente")]
    [InlineData("competitionLevelId=Inexistente")]
    public async Task List_made_only_of_unknown_values_returns_empty_result(string unknownQuery)
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("disc-norm-unknown");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            await InsertNormalizationFixturesAsync(factory, userId);

            Assert.Empty(await CollectIdsAsync(client, token, $"startsOnDate={Iso(Day(NormalizationSlot))}&{unknownQuery}"));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private sealed record ListedOccurrence(Guid OccurrenceId, DateTimeOffset StartsAt);

    private sealed record FirstPage(int TotalCount, List<Guid> Ids);

    private static async Task<HttpResponseMessage> GetListAsync(HttpClient client, string token, string query)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, MatchesPath + query);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    /// <summary>
    /// Varre todas as páginas (pageSize 50) com o filtro dado e devolve os
    /// <c>OccurrenceId</c> na ordem retornada. Confere 200 em cada página,
    /// <c>hasNextPage</c> coerente e ausência de repetição.
    /// </summary>
    private static async Task<List<Guid>> CollectIdsAsync(HttpClient client, string token, string filter)
    {
        var ids = new List<Guid>();
        var page = 1;

        while (true)
        {
            using var response = await GetListAsync(client, token, $"?{filter}&page={page}&pageSize=50");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;

            foreach (var element in root.GetProperty("items").EnumerateArray())
            {
                ids.Add(element.GetProperty("occurrenceId").GetGuid());
            }

            if (!root.GetProperty("hasNextPage").GetBoolean())
            {
                break;
            }

            page++;
        }

        Assert.Equal(ids.Count, ids.Distinct().Count());
        return ids;
    }

    private static async Task<FirstPage> FirstPageAsync(HttpClient client, string token, string query)
    {
        using var response = await GetListAsync(client, token, query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;

        var ids = root.GetProperty("items")
            .EnumerateArray()
            .Select(element => element.GetProperty("occurrenceId").GetGuid())
            .ToList();

        return new FirstPage(root.GetProperty("totalCount").GetInt32(), ids);
    }

    /// <summary>
    /// Cinco fixtures do dia com faixas etárias distintas, em ordem cronológica:
    /// F1 [18,30] 10:00, F2 [40,60] 11:00, F3 [null,null] 12:00, F4 [null,16] 13:00, F5 [50,null] 14:00.
    /// </summary>
    private static async Task<(Guid F1, Guid F2, Guid F3, Guid F4, Guid F5)> InsertAgeFixturesAsync(
        MatchTestFactory factory,
        Guid userId,
        DateOnly day)
    {
        var f1 = await InsertAsync(factory, userId, AtLocal(day, 10), minAge: 18, maxAge: 30);
        var f2 = await InsertAsync(factory, userId, AtLocal(day, 11), minAge: 40, maxAge: 60);
        var f3 = await InsertAsync(factory, userId, AtLocal(day, 12));
        var f4 = await InsertAsync(factory, userId, AtLocal(day, 13), maxAge: 16);
        var f5 = await InsertAsync(factory, userId, AtLocal(day, 14), minAge: 50);
        return (f1, f2, f3, f4, f5);
    }

    /// <summary>
    /// Insere uma partida e uma ocorrência direto via <see cref="Fecha11DbContext"/>
    /// e devolve o <c>OccurrenceId</c>. Mesmo padrão de <c>MatchListingTests.InsertFixtureAsync</c>,
    /// com os campos que esta fatia filtra (idade, categoria, nível, gratuidade, capacidade, <c>CreatedAt</c>).
    /// </summary>
    private static async Task<Guid> InsertAsync(
        MatchTestFactory factory,
        Guid organizerId,
        DateTimeOffset startsAt,
        string sport = "Futsal",
        string level = "Recreativo",
        bool isFree = true,
        decimal? price = null,
        int totalCapacity = 10,
        int? minAge = null,
        int? maxAge = null,
        DateTimeOffset? createdAt = null)
    {
        var match = new Match
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = "Partida de filtro",
            SportCategoryId = sport,
            CompetitionLevelId = level,
            MinAge = minAge,
            MaxAge = maxAge,
            IsFree = isFree,
            PricePerParticipant = isFree ? null : price ?? 30m,
            ApprovalMode = MatchApprovalMode.Manual,
            Status = MatchStatus.Active,
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow,
        };

        var occurrence = new MatchOccurrence
        {
            Id = Guid.NewGuid(),
            MatchId = match.Id,
            StartsAt = startsAt,
            EndsAt = startsAt.AddHours(2),
            TotalCapacity = totalCapacity,
            MinimumPlayers = 1,
            Status = MatchOccurrenceStatus.Active,
        };

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Match>().Add(match);
        db.Set<MatchLocation>().Add(FixtureLocation(match.Id));
        db.Set<MatchOccurrence>().Add(occurrence);
        await db.SaveChangesAsync();

        return occurrence.Id;
    }
}
