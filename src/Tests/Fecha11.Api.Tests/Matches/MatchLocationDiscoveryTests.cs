using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Matches.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Fatia 1b da spec 0008 (<c>.plans/0008-location-discovery-filters-plan.md</c>):
/// localização de referência, raio, <c>distanceKm</c> e ordenação por distância
/// em <c>GET /api/v1/matches</c> (PostGIS, <c>geography</c>), além da busca
/// manual <c>POST /api/v1/matches/search-location</c> e do rate limit
/// <c>LocationSearch</c>. Contra Postgres real.
///
/// Coordenadas: a referência é a Av. Paulista (MASP, ≈ -23.561414, -46.655881).
/// O Largo da Batata fica a ≈ 3,755 km dela (haversine com as coordenadas
/// abaixo; tolerância de ±500 m, cobrindo a diferença entre geodésica
/// elipsoidal e esférica e a imprecisão de ~100 m das coordenadas aproximadas).
/// Os demais pontos são deslocamentos em linha reta a partir da referência
/// (norte/leste, em km), para fixar distâncias longe das bordas de raio.
///
/// Isolamento: cada teste usa um dia próprio (<c>startsOnDate</c>), então a
/// consulta só enxerga as fixtures do próprio teste. Fixtures entram direto via
/// <see cref="Fecha11DbContext"/> com <see cref="FixtureLocation"/> (a listagem
/// faz inner join com <c>MatchLocations</c>).
/// </summary>
public sealed class MatchLocationDiscoveryTests
{
    /// <summary>Base de datas futuras distantes, separada das usadas por <c>MatchDiscoveryFiltersTests</c>.</summary>
    private static readonly DateOnly DayBase = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(700);

    private static DateOnly Day(int slot) => DayBase.AddDays(slot);

    private const double RefLat = -23.561414;
    private const double RefLng = -46.655881;

    /// <summary>Largo da Batata (Pinheiros), coordenada aproximada.</summary>
    private const double BatataLat = -23.567600;
    private const double BatataLng = -46.692100;

    /// <summary>Distância haversine Paulista (ref) ↔ Largo da Batata, em km (tolerância ±0,5 km).</summary>
    private const double ExpectedBatataKm = 3.755;

    private const double DistanceToleranceKm = 0.5;

    private static (double Lat, double Lng) Offset(double northKm, double eastKm) =>
        (RefLat + northKm / 111.195, RefLng + eastKm / (111.320 * Math.Cos(RefLat * Math.PI / 180)));

    private static (double Lat, double Lng) Batata => (BatataLat, BatataLng);

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Inv(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static DateTimeOffset AtLocal(DateOnly day, int hour) =>
        new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, 0)), TimeSpan.FromHours(-3)).ToUniversalTime();

    /// <summary>Filtro base: dia do teste + referência (Paulista), com <c>radiusKm</c> opcional.</summary>
    private static string Near(DateOnly day, string? extra = null) =>
        $"startsOnDate={Iso(day)}&lat={Inv(RefLat)}&lng={Inv(RefLng)}" + (extra is null ? "" : "&" + extra);

    // ---------------------------------------------------------------------
    // Distância real (PostGIS geography) e raio.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Distance_from_paulista_to_largo_da_batata_matches_haversine_within_tolerance()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-real-pair");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(1);

            var batata = await InsertAsync(factory, userId, AtLocal(day, 10), Batata);

            var items = await CollectAsync(client, token, Near(day));

            var item = Assert.Single(items);
            Assert.Equal(batata, item.OccurrenceId);
            Assert.NotNull(item.DistanceKm);
            // Se a coluna fosse geometry (graus) em vez de geography, o valor
            // sairia na ordem de 0,03 "km" e falharia aqui.
            Assert.InRange(item.DistanceKm.Value, ExpectedBatataKm - DistanceToleranceKm, ExpectedBatataKm + DistanceToleranceKm);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Explicit_radius_5km_includes_near_excludes_far_and_30km_includes_far()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-radius");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(2);

            var near = await InsertAsync(factory, userId, AtLocal(day, 10), Batata);
            var far = await InsertAsync(factory, userId, AtLocal(day, 11), Offset(25, 0));

            var ids5 = await CollectAsync(client, token, Near(day, "radiusKm=5"));
            Assert.Contains(ids5, item => item.OccurrenceId == near);
            Assert.DoesNotContain(ids5, item => item.OccurrenceId == far);

            var ids20 = await CollectAsync(client, token, Near(day, "radiusKm=20"));
            Assert.DoesNotContain(ids20, item => item.OccurrenceId == far);

            var ids30 = await CollectAsync(client, token, Near(day, "radiusKm=30"));
            var farItem = Assert.Single(ids30, item => item.OccurrenceId == far);
            Assert.NotNull(farItem.DistanceKm);
            Assert.InRange(farItem.DistanceKm.Value, 24.5, 25.5);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Radius_defaults_to_10km_when_location_known_and_radius_is_absent_or_invalid()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-default-radius");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(3);

            // 7 km: dentro do default de 10 km, fora de um raio explícito de 5 km.
            var mid = await InsertAsync(factory, userId, AtLocal(day, 10), Offset(0, 7));
            var far = await InsertAsync(factory, userId, AtLocal(day, 11), Offset(25, 0));

            var absent = await CollectAsync(client, token, Near(day));
            Assert.Contains(absent, item => item.OccurrenceId == mid);
            Assert.DoesNotContain(absent, item => item.OccurrenceId == far);

            var explicit5 = await CollectAsync(client, token, Near(day, "radiusKm=5"));
            Assert.DoesNotContain(explicit5, item => item.OccurrenceId == mid);

            foreach (var invalid in new[] { "7", "0", "100", "abc", "", "10.5", "-10" })
            {
                var ids = await CollectAsync(client, token, Near(day, "radiusKm=" + Uri.EscapeDataString(invalid)));
                Assert.True(ids.Any(item => item.OccurrenceId == mid), $"radiusKm='{invalid}' deveria cair no default de 10 km e incluir 7 km.");
                Assert.False(ids.Any(item => item.OccurrenceId == far), $"radiusKm='{invalid}' deveria cair no default de 10 km e excluir 25 km.");
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Sort_by_distance_orders_ascending_and_breaks_ties_by_occurrence_id()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-sort-dist");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(4);

            // Inseridas fora de ordem de distância, propositalmente.
            var far = await InsertAsync(factory, userId, AtLocal(day, 9), Offset(25, 0));
            var mid = await InsertAsync(factory, userId, AtLocal(day, 10), Offset(0, 7));
            var tieA = await InsertAsync(factory, userId, AtLocal(day, 11), Offset(0, 5));
            var east3 = await InsertAsync(factory, userId, AtLocal(day, 12), Offset(0, 3));
            var batata = await InsertAsync(factory, userId, AtLocal(day, 13), Batata);
            // Mesmo ponto e mesmo StartsAt: o único critério que sobra é o OccurrenceId.
            // (Com StartsAt diferente, o desempate por StartsAt viria antes do Id.)
            var tieB = await InsertAsync(factory, userId, AtLocal(day, 11), Offset(0, 5));

            var items = await CollectAsync(client, token, Near(day, "radiusKm=30&sortBy=Distance"));

            // Desempate por OccurrenceId ascendente na ordem do Postgres: uuid compara os 16 bytes
            // em ordem, o que coincide com a ordem ordinal do texto hexadecimal minúsculo ("D").
            // Não usar Guid.CompareTo: o .NET compara os 3 primeiros campos em little-endian.
            var ties = new[] { tieA, tieB }.OrderBy(id => id.ToString("D"), StringComparer.Ordinal).ToArray();

            Assert.Equal(new[] { east3, batata, ties[0], ties[1], mid, far }, Ids(items));

            var distances = items.Select(item => item.DistanceKm!.Value).ToList();
            Assert.Equal(distances.OrderBy(d => d).ToList(), distances);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Sem localização conhecida: distanceKm null, sem filtro de raio, sortBy=Distance = Soon.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Without_location_distance_is_null_and_radius_is_not_applied()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-none");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(5);

            var near = await InsertAsync(factory, userId, AtLocal(day, 10), Batata);
            var far = await InsertAsync(factory, userId, AtLocal(day, 11), Offset(25, 0));

            // radiusKm=5 é ignorado sem localização: o 25 km continua listado.
            var items = await CollectAsync(client, token, $"startsOnDate={Iso(day)}&radiusKm=5");

            Assert.Equal(new[] { near, far }, Ids(items));
            Assert.All(items, item => Assert.Null(item.DistanceKm));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Sort_by_distance_without_location_behaves_exactly_like_soon()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-sort-fallback");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(6);

            await InsertAsync(factory, userId, AtLocal(day, 15), Offset(25, 0));
            await InsertAsync(factory, userId, AtLocal(day, 9), Batata);
            await InsertAsync(factory, userId, AtLocal(day, 12), Offset(0, 3));
            await InsertAsync(factory, userId, AtLocal(day, 12), Offset(0, 7));

            var soon = await CollectAsync(client, token, $"startsOnDate={Iso(day)}&sortBy=Soon");
            var distanceNoLocation = await CollectAsync(client, token, $"startsOnDate={Iso(day)}&sortBy=Distance");

            Assert.Equal(Ids(soon), Ids(distanceNoLocation));
            Assert.All(distanceNoLocation, item => Assert.Null(item.DistanceKm));

            // Localização inválida também conta como "sem localização".
            var distanceInvalidLocation = await CollectAsync(client, token, $"startsOnDate={Iso(day)}&sortBy=Distance&lat=91&lng={Inv(RefLng)}");
            Assert.Equal(Ids(soon), Ids(distanceInvalidLocation));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Only_one_of_lat_lng_valid_is_treated_as_no_location_all_or_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-partial");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(7);

            var far = await InsertAsync(factory, userId, AtLocal(day, 10), Offset(25, 0));
            var near = await InsertAsync(factory, userId, AtLocal(day, 11), Batata);

            var variants = new[]
            {
                $"lat={Inv(RefLat)}",
                $"lng={Inv(RefLng)}",
                $"lat={Inv(RefLat)}&lng=abc",
                $"lat={Inv(RefLat)}&lng=181",
                "lat=91&lng=" + Inv(RefLng),
                $"lat={Inv(RefLat)}&lng=" + Uri.EscapeDataString("-46,655881"),
            };

            foreach (var variant in variants)
            {
                var items = await CollectAsync(client, token, $"startsOnDate={Iso(day)}&radiusKm=5&{variant}");

                Assert.True(Ids(items).ToHashSet().SetEquals(new[] { far, near }),
                    $"Variante '{variant}' deveria tratar a localização como ausente (sem filtro de raio).");
                Assert.All(items, item => Assert.Null(item.DistanceKm));
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Malformed_coordinates_are_treated_as_absent_and_never_return_400()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-malformed");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var day = Day(8);

            var near = await InsertAsync(factory, userId, AtLocal(day, 10), Batata);
            var far = await InsertAsync(factory, userId, AtLocal(day, 11), Offset(25, 0));

            var pairs = new (string Lat, string Lng)[]
            {
                ("NaN", Inv(RefLng)),
                (Inv(RefLat), "NaN"),
                ("Infinity", Inv(RefLng)),
                (Inv(RefLat), "-Infinity"),
                ("1e400", Inv(RefLng)),
                ("-23,561414", "-46,655881"),
                ("", ""),
                ("abc", "xyz"),
                ("-90.0001", Inv(RefLng)),
                (Inv(RefLat), "180.0001"),
            };

            foreach (var (lat, lng) in pairs)
            {
                var query = $"startsOnDate={Iso(day)}&radiusKm=5&lat={Uri.EscapeDataString(lat)}&lng={Uri.EscapeDataString(lng)}";

                // CollectAsync já exige 200 em cada página.
                var items = await CollectAsync(client, token, query);

                Assert.True(Ids(items).ToHashSet().SetEquals(new[] { near, far }),
                    $"lat='{lat}' lng='{lng}' deveria ser tratado como ausente (sem filtro de raio).");
                Assert.All(items, item => Assert.Null(item.DistanceKm));
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // POST /api/v1/matches/search-location — busca manual de endereço.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Search_location_success_returns_coordinates_and_sends_trimmed_text()
    {
        var geocoder = new RecordingAddressGeocoder();
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-search-ok");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostSearchAsync(client, token, new Dictionary<string, object?>
            {
                ["address"] = "   Av. Paulista, 1578   ",
            });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(RecordingAddressGeocoder.Resolved.Latitude, json.RootElement.GetProperty("latitude").GetDouble());
            Assert.Equal(RecordingAddressGeocoder.Resolved.Longitude, json.RootElement.GetProperty("longitude").GetDouble());

            Assert.Equal(new[] { "Av. Paulista, 1578" }, geocoder.FreeTextQueries);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Search_location_rejects_blank_short_and_long_input_without_calling_geocoder()
    {
        var geocoder = new RecordingAddressGeocoder();
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-search-invalid");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            var invalidValues = new string?[]
            {
                "",
                "   ",
                "a",
                "ab",
                "  ab  ",
                new string('x', 201),
                "  " + new string('x', 201) + "  ",
            };

            foreach (var value in invalidValues)
            {
                using var response = await PostSearchAsync(client, token, new Dictionary<string, object?> { ["address"] = value });

                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.True(json.RootElement.TryGetProperty("errors", out _), $"Valor '{value}' deveria devolver ValidationProblemDetails.");
            }

            // Corpo sem o campo (Address = null) também é 400 sem chamar o geocodificador.
            using (var missing = await PostSearchAsync(client, token, new Dictionary<string, object?>()))
            {
                Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
            }

            Assert.Empty(geocoder.FreeTextQueries);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Search_location_accepts_exactly_200_characters_after_trim()
    {
        var geocoder = new RecordingAddressGeocoder();
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-search-200");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var atLimit = new string('x', 200);

            using var response = await PostSearchAsync(client, token, new Dictionary<string, object?>
            {
                ["address"] = "  " + atLimit + "  ",
            });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new[] { atLimit }, geocoder.FreeTextQueries);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Search_location_not_found_returns_400_address_not_geocoded()
    {
        var geocoder = new RecordingAddressGeocoder { Resolve = _ => null };
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-search-notfound");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostSearchAsync(client, token, new Dictionary<string, object?>
            {
                ["address"] = "Rua que não existe, 0",
            });

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("https://fecha11.app/errors/address-not-geocoded", await ReadProblemTypeAsync(response));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Search_location_service_failure_returns_503_geocoding_unavailable()
    {
        var geocoder = new RecordingAddressGeocoder { FailWithUnavailable = true };
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-search-503");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await PostSearchAsync(client, token, new Dictionary<string, object?>
            {
                ["address"] = "Av. Paulista, 1578",
            });

            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("https://fecha11.app/errors/geocoding-unavailable", await ReadProblemTypeAsync(response));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Search_location_rate_limit_returns_429_on_third_call_for_the_same_user()
    {
        var geocoder = new RecordingAddressGeocoder();
        await using var factory = new LocationSearchLimitFactory(geocoder, permitLimit: 2);
        using var client = factory.CreateClient();
        var email = UniqueEmail("loc-rl-same");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            for (var attempt = 1; attempt <= 2; attempt++)
            {
                using var ok = await PostSearchAsync(client, token, new Dictionary<string, object?> { ["address"] = "Av. Paulista, 1578" });
                Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            }

            using var limited = await PostSearchAsync(client, token, new Dictionary<string, object?> { ["address"] = "Av. Paulista, 1578" });
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.Equal("https://fecha11.app/errors/too-many-requests", await ReadProblemTypeAsync(limited));

            // O 429 corta antes do caso de uso: o geocodificador não foi chamado a mais.
            Assert.Equal(2, geocoder.FreeTextQueries.Count);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    /// <summary>
    /// Regressão: a partição do <c>LocationSearch</c> é por usuário autenticado
    /// (claim <c>NameIdentifier</c>), não só por IP. No <c>TestServer</c> o IP de
    /// origem é nulo para todas as requisições, então, se a partição caísse só em
    /// IP, o Usuário B também seria bloqueado logo após o Usuário A.
    /// </summary>
    [Fact]
    public async Task Search_location_rate_limit_is_partitioned_per_authenticated_user()
    {
        var geocoder = new RecordingAddressGeocoder();
        await using var factory = new LocationSearchLimitFactory(geocoder, permitLimit: 2);
        using var client = factory.CreateClient();
        var emailA = UniqueEmail("loc-rl-userA");
        var emailB = UniqueEmail("loc-rl-userB");

        try
        {
            var (_, tokenA) = await CreateVerifiedUserAsync(factory, client, emailA);
            var (_, tokenB) = await CreateVerifiedUserAsync(factory, client, emailB);

            for (var attempt = 1; attempt <= 2; attempt++)
            {
                using var ok = await PostSearchAsync(client, tokenA, new Dictionary<string, object?> { ["address"] = "Av. Paulista, 1578" });
                Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            }

            using (var limitedA = await PostSearchAsync(client, tokenA, new Dictionary<string, object?> { ["address"] = "Av. Paulista, 1578" }))
            {
                Assert.Equal(HttpStatusCode.TooManyRequests, limitedA.StatusCode);
            }

            // Usuário B, mesmo IP (nulo no TestServer), token diferente: NÃO pode dar 429.
            using var okB = await PostSearchAsync(client, tokenB, new Dictionary<string, object?> { ["address"] = "Av. Paulista, 1578" });
            Assert.Equal(HttpStatusCode.OK, okB.StatusCode);

            Assert.Equal(3, geocoder.FreeTextQueries.Count);
        }
        finally
        {
            await CleanupAsync(factory, emailA);
            await CleanupAsync(factory, emailB);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private sealed record Listed(Guid OccurrenceId, double? DistanceKm);

    private static List<Guid> Ids(IEnumerable<Listed> items) => items.Select(item => item.OccurrenceId).ToList();

    /// <summary>
    /// Insere partida + localização + ocorrência direto no banco (ver
    /// <see cref="FixtureLocation"/>) e devolve o <c>OccurrenceId</c>.
    /// </summary>
    private static async Task<Guid> InsertAsync(
        MatchTestFactory factory,
        Guid organizerId,
        DateTimeOffset startsAt,
        (double Lat, double Lng) at)
    {
        var match = new Match
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = "Partida de localização",
            SportCategoryId = "Futsal",
            CompetitionLevelId = "Recreativo",
            IsFree = true,
            PricePerParticipant = null,
            ApprovalMode = MatchApprovalMode.Manual,
            Status = MatchStatus.Active,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        var occurrence = new MatchOccurrence
        {
            Id = Guid.NewGuid(),
            MatchId = match.Id,
            StartsAt = startsAt,
            EndsAt = startsAt.AddHours(2),
            TotalCapacity = 10,
            MinimumPlayers = 1,
            Status = MatchOccurrenceStatus.Active,
        };

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Match>().Add(match);
        db.Set<MatchLocation>().Add(FixtureLocation(match.Id, at.Lat, at.Lng));
        db.Set<MatchOccurrence>().Add(occurrence);
        await db.SaveChangesAsync();

        return occurrence.Id;
    }

    /// <summary>Varre todas as páginas (pageSize 50), exigindo 200 em cada uma, e devolve item a item com <c>distanceKm</c>.</summary>
    private static async Task<List<Listed>> CollectAsync(HttpClient client, string token, string filter)
    {
        var all = new List<Listed>();
        var page = 1;

        while (true)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"{MatchesPath}?{filter}&page={page}&pageSize=50");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var root = json.RootElement;

            foreach (var element in root.GetProperty("items").EnumerateArray())
            {
                var distance = element.GetProperty("distanceKm");
                all.Add(new Listed(
                    element.GetProperty("occurrenceId").GetGuid(),
                    distance.ValueKind == JsonValueKind.Null ? null : distance.GetDouble()));
            }

            if (!root.GetProperty("hasNextPage").GetBoolean())
            {
                break;
            }

            page++;
        }

        Assert.Equal(all.Count, all.Select(item => item.OccurrenceId).Distinct().Count());
        return all;
    }

    private static async Task<HttpResponseMessage> PostSearchAsync(HttpClient client, string token, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{MatchesPath}/search-location")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await client.SendAsync(request);
    }

    private static async Task<string?> ReadProblemTypeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("type", out var type) ? type.GetString() : null;
    }

    /// <summary>Geocodificador de teste para a busca manual: grava as consultas recebidas e pode simular falha ou "não encontrado".</summary>
    private sealed class RecordingAddressGeocoder : IAddressGeocoder
    {
        public static readonly GeocodingResult Resolved = new(-23.5614, -46.6559);

        public List<string> FreeTextQueries { get; } = [];

        public Func<string, GeocodingResult?> Resolve { get; init; } = _ => Resolved;

        public bool FailWithUnavailable { get; init; }

        public Task<GeocodingResult?> GeocodeAsync(GeocodingAddress address, CancellationToken cancellationToken) =>
            Task.FromResult<GeocodingResult?>(FakeAddressGeocoder.FixedResult);

        public Task<GeocodingResult?> GeocodeFreeTextAsync(string query, CancellationToken cancellationToken)
        {
            FreeTextQueries.Add(query);

            if (FailWithUnavailable)
            {
                throw new GeocodingUnavailableException("Falha simulada do geocodificador (teste de busca manual).");
            }

            return Task.FromResult(Resolve(query));
        }
    }

    /// <summary>
    /// Host de integração igual a <c>MatchTestFactory</c>, mas com o limite do
    /// <c>LocationSearch</c> configurável (o <c>appsettings.Development.json</c>
    /// usa 100, alto demais para o teste). <c>UseSetting</c> tem precedência
    /// sobre o appsettings.
    /// </summary>
    private sealed class LocationSearchLimitFactory(IAddressGeocoder geocoder, int permitLimit) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Hangfire:StartServer", "false");
            builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
            builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
            builder.UseSetting("RateLimiting:LocationSearch:PermitLimit", permitLimit.ToString(CultureInfo.InvariantCulture));

            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IAddressGeocoder>();
                services.AddSingleton(geocoder);
            });
        }
    }
}
