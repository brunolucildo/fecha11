using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Matches.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Fatia 2 da spec 0006 (`.plans/0006-match-creation-plan.md`): edição
/// (<c>PATCH /api/v1/matches/{id}</c>) e cancelamento
/// (<c>POST /api/v1/matches/{id}/cancel</c>) contra Postgres real. Cobre R8,
/// R9, R10 e R11 (geocodificação na edição). Reaproveita os helpers de
/// <see cref="MatchCreationTests"/> (registro/confirmação/login, criação de
/// partida, fábrica de host, asserts de Problem Details).
/// </summary>
public sealed class MatchEditCancelTests
{
    private const string NotOrganizerType = "https://fecha11.app/errors/not-organizer";
    private const string MatchNotFoundType = "https://fecha11.app/errors/match-not-found";
    private const string MatchCancelledType = "https://fecha11.app/errors/match-cancelled";
    private const string OccurrenceAlreadyStartedType = "https://fecha11.app/errors/occurrence-already-started";

    // ---------------------------------------------------------------------
    // PATCH — sucesso (R8, R11)
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Full_valid_edit_returns_200_and_persists_every_field_including_address()
    {
        var geocoder = new CountingAddressGeocoder();
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var email = UniqueEmail("edit-full");

        try
        {
            var (userId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await CreateMatchAsync(client, token);

            var start = FutureStart().AddDays(1);
            var body = ValidBody();
            body["name"] = "  Pelada de Sábado  ";
            body["description"] = "Nova descrição";
            body["sportCategoryId"] = "Society";
            body["competitionLevelId"] = "Rachao";
            body["minAge"] = 20;
            body["maxAge"] = 40;
            body["isFree"] = false;
            body["pricePerParticipant"] = 25m;
            body["approvalMode"] = "Automatic";
            body["additionalInstructions"] = "Chegar cedo";
            body["startsAt"] = start;
            body["endsAt"] = start.AddHours(3);
            body["totalCapacity"] = 14;
            body["minimumPlayers"] = 8;
            body["addressStreet"] = "Avenida Paulista, 1000";
            body["addressNeighborhood"] = "Bela Vista";
            body["addressCity"] = "São Paulo";
            body["addressState"] = "SP";
            body["addressZipCode"] = "01310100";

            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(matchId, json.RootElement.GetProperty("id").GetGuid());

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

            var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
            Assert.Equal(userId, match.OrganizerId);
            Assert.Equal("Pelada de Sábado", match.Name);
            Assert.Equal("Nova descrição", match.Description);
            Assert.Equal("Society", match.SportCategoryId);
            Assert.Equal("Rachao", match.CompetitionLevelId);
            Assert.Equal(20, match.MinAge);
            Assert.Equal(40, match.MaxAge);
            Assert.False(match.IsFree);
            Assert.Equal(25.00m, match.PricePerParticipant);
            Assert.Equal(MatchApprovalMode.Automatic, match.ApprovalMode);
            Assert.Equal("Chegar cedo", match.AdditionalInstructions);
            Assert.Equal(MatchStatus.Active, match.Status);

            var occurrence = await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.MatchId == matchId);
            Assert.Equal(start, occurrence.StartsAt);
            Assert.Equal(start.AddHours(3), occurrence.EndsAt);
            Assert.Equal(14, occurrence.TotalCapacity);
            Assert.Equal(8, occurrence.MinimumPlayers);

            var location = await db.Set<MatchLocation>().AsNoTracking().SingleAsync(l => l.Id == matchId);
            Assert.Equal("Avenida Paulista, 1000", location.AddressStreet);
            Assert.Equal("Bela Vista", location.AddressNeighborhood);
            Assert.Equal("São Paulo", location.AddressCity);
            Assert.Equal("SP", location.AddressState);
            Assert.Equal("01310100", location.AddressZipCode);

            // 1 chamada na criação + 1 na edição (endereço mudou).
            Assert.Equal(2, geocoder.Calls);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Edit_without_address_change_does_not_call_geocoder_again()
    {
        var geocoder = new CountingAddressGeocoder();
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var email = UniqueEmail("edit-noaddr");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await CreateMatchAsync(client, token);
            Assert.Equal(1, geocoder.Calls);

            var body = ValidBody();
            body["name"] = "Nome Novo Sem Endereço";

            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(1, geocoder.Calls); // nenhuma nova chamada ao geocodificador
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Edit_changing_address_calls_geocoder_again_and_stores_new_coordinates()
    {
        var geocoder = new CountingAddressGeocoder();
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var email = UniqueEmail("edit-geo");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await CreateMatchAsync(client, token);
            Assert.Equal(1, geocoder.Calls);

            // Rio de Janeiro: coordenadas diferentes do FixedResult (São Paulo).
            geocoder.NextResult = new GeocodingResult(Latitude: -22.9068, Longitude: -43.1729);

            var body = ValidBody();
            body["addressStreet"] = "Avenida Atlântica, 500";
            body["addressNeighborhood"] = "Copacabana";
            body["addressCity"] = "Rio de Janeiro";
            body["addressState"] = "RJ";
            body["addressZipCode"] = "22021001";

            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(2, geocoder.Calls);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var (x, y) = await ReadCoordinatesRawAsync(db, matchId);
            Assert.Equal(-43.1729, x, precision: 4);
            Assert.Equal(-22.9068, y, precision: 4);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // PATCH — recusas (ordem 400 model binding → 404 → 403 → 409 → 400 → 503)
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Edit_with_required_field_missing_returns_400_and_changes_nothing()
    {
        var geocoder = new CountingAddressGeocoder();
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var email = UniqueEmail("edit-missing");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await CreateMatchAsync(client, token);

            var body = ValidBody();
            body.Remove("name"); // campo required ausente

            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, token);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(1, geocoder.Calls);
            await AssertStoredNameAsync(factory, matchId, "Pelada da Quarta");
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Edit_by_non_organizer_returns_403_not_organizer_and_changes_nothing()
    {
        var geocoder = new CountingAddressGeocoder();
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("edit-org");
        var otherEmail = UniqueEmail("edit-other");

        try
        {
            var (_, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, otherToken) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var matchId = await CreateMatchAsync(client, organizerToken);

            var body = ValidBody();
            body["name"] = "Invadida";

            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, otherToken);

            await AssertProblemAsync(response, HttpStatusCode.Forbidden, NotOrganizerType);
            await AssertStoredNameAsync(factory, matchId, "Pelada da Quarta");
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, otherEmail);
        }
    }

    [Fact]
    public async Task Edit_of_unknown_match_returns_404_match_not_found()
    {
        await using var factory = new MatchTestFactory(new CountingAddressGeocoder());
        using var client = factory.CreateClient();
        var email = UniqueEmail("edit-404");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{Guid.NewGuid()}", ValidBody(), token);

            await AssertProblemAsync(response, HttpStatusCode.NotFound, MatchNotFoundType);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Edit_of_cancelled_match_returns_409_match_cancelled()
    {
        await using var factory = new MatchTestFactory(new CountingAddressGeocoder());
        using var client = factory.CreateClient();
        var email = UniqueEmail("edit-cancelled");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await CreateMatchAsync(client, token);

            using var cancel = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel", null, token);
            Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);

            var body = ValidBody();
            body["name"] = "Depois de cancelada";

            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, token);

            await AssertProblemAsync(response, HttpStatusCode.Conflict, MatchCancelledType);
            await AssertStoredNameAsync(factory, matchId, "Pelada da Quarta");
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Edit_of_match_whose_occurrence_already_started_returns_409_occurrence_already_started()
    {
        await using var factory = new MatchTestFactory(new CountingAddressGeocoder());
        using var client = factory.CreateClient();
        var email = UniqueEmail("edit-started");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await CreateMatchAsync(client, token);
            await MoveOccurrenceStartToPastAsync(factory, matchId);

            var body = ValidBody();
            body["name"] = "Depois de começar";

            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, token);

            await AssertProblemAsync(response, HttpStatusCode.Conflict, OccurrenceAlreadyStartedType);
            await AssertStoredNameAsync(factory, matchId, "Pelada da Quarta");
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // Revalidação das regras de negócio do POST (R1–R6) no PATCH — casos representativos.
    [Theory]
    [InlineData("price-negative", "PricePerParticipant")]
    [InlineData("minAge-greater-than-maxAge", "MaxAge")]
    [InlineData("name-too-short", "Name")]
    public async Task Edit_revalidates_business_rules_and_returns_400_naming_the_field(string caseId, string field)
    {
        var geocoder = new CountingAddressGeocoder();
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var email = UniqueEmail("edit-revalid");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await CreateMatchAsync(client, token);

            var body = ValidBody();
            ApplyRefusal(body, caseId);

            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, token);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            AssertErrorForField(problem.RootElement, field);
            Assert.Equal(1, geocoder.Calls);
            await AssertStoredNameAsync(factory, matchId, "Pelada da Quarta");
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Edit_with_geocoding_unavailable_returns_503_and_changes_nothing()
    {
        var geocoder = new CountingAddressGeocoder();
        await using var factory = new MatchTestFactory(geocoder);
        using var client = factory.CreateClient();
        var email = UniqueEmail("edit-unavail");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await CreateMatchAsync(client, token);

            geocoder.FailNextCall = true;

            var body = ValidBody();
            body["name"] = "Com falha de geocodificação";
            body["addressStreet"] = "Rua Nova, 1";

            using var response = await SendAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, token);

            await AssertProblemAsync(response, HttpStatusCode.ServiceUnavailable, GeocodingUnavailableType);
            await AssertStoredNameAsync(factory, matchId, "Pelada da Quarta");
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // POST .../cancel (R9, R10)
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Cancel_by_organizer_returns_200_and_sets_match_and_occurrence_to_cancelled()
    {
        await using var factory = new MatchTestFactory(new CountingAddressGeocoder());
        using var client = factory.CreateClient();
        var email = UniqueEmail("cancel-ok");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await CreateMatchAsync(client, token);

            using var response = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel", null, token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("Cancelled", json.RootElement.GetProperty("status").GetString());
            Assert.Equal("Cancelled", json.RootElement.GetProperty("occurrenceStatus").GetString());

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

            var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
            Assert.Equal(MatchStatus.Cancelled, match.Status);

            var occurrence = await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.MatchId == matchId);
            Assert.Equal(MatchOccurrenceStatus.Cancelled, occurrence.Status);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancel_twice_is_idempotent_and_both_calls_return_200()
    {
        await using var factory = new MatchTestFactory(new CountingAddressGeocoder());
        using var client = factory.CreateClient();
        var email = UniqueEmail("cancel-idem");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await CreateMatchAsync(client, token);

            using var first = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel", null, token);
            using var second = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel", null, token);

            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
            Assert.Equal(MatchStatus.Cancelled, match.Status);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancel_by_non_organizer_returns_403_not_organizer_and_changes_nothing()
    {
        await using var factory = new MatchTestFactory(new CountingAddressGeocoder());
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("cancel-org");
        var otherEmail = UniqueEmail("cancel-other");

        try
        {
            var (_, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, otherToken) = await CreateVerifiedUserAsync(factory, client, otherEmail);
            var matchId = await CreateMatchAsync(client, organizerToken);

            using var response = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel", null, otherToken);

            await AssertProblemAsync(response, HttpStatusCode.Forbidden, NotOrganizerType);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
            Assert.Equal(MatchStatus.Active, match.Status);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, otherEmail);
        }
    }

    [Fact]
    public async Task Cancel_of_unknown_match_returns_404_match_not_found()
    {
        await using var factory = new MatchTestFactory(new CountingAddressGeocoder());
        using var client = factory.CreateClient();
        var email = UniqueEmail("cancel-404");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{Guid.NewGuid()}/cancel", null, token);

            await AssertProblemAsync(response, HttpStatusCode.NotFound, MatchNotFoundType);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancel_works_after_occurrence_already_started()
    {
        await using var factory = new MatchTestFactory(new CountingAddressGeocoder());
        using var client = factory.CreateClient();
        var email = UniqueEmail("cancel-past");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);
            var matchId = await CreateMatchAsync(client, token);
            await MoveOccurrenceStartToPastAsync(factory, matchId);

            using var response = await SendAsync(client, HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel", null, token);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
            var occurrence = await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.MatchId == matchId);
            Assert.Equal(MatchStatus.Cancelled, match.Status);
            Assert.Equal(MatchOccurrenceStatus.Cancelled, occurrence.Status);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    /// <summary>Geocodificador que conta chamadas e pode simular falha de serviço na próxima chamada.</summary>
    private sealed class CountingAddressGeocoder : IAddressGeocoder
    {
        public int Calls { get; private set; }

        public GeocodingResult? NextResult { get; set; } = FakeAddressGeocoder.FixedResult;

        public bool FailNextCall { get; set; }

        public async Task<GeocodingResult?> GeocodeAsync(GeocodingAddress address, CancellationToken cancellationToken)
        {
            Calls++;

            if (FailNextCall)
            {
                FailNextCall = false;
                throw new GeocodingUnavailableException("Falha simulada do geocodificador (teste de edição).");
            }

            await Task.CompletedTask;
            return NextResult;
        }

        public async Task<GeocodingResult?> GeocodeFreeTextAsync(string query, CancellationToken cancellationToken)
        {
            Calls++;

            if (FailNextCall)
            {
                FailNextCall = false;
                throw new GeocodingUnavailableException("Falha simulada do geocodificador (busca livre de teste).");
            }

            await Task.CompletedTask;
            return NextResult;
        }
    }

    /// <summary>Cria uma partida válida pelo <c>POST</c> e devolve o id (201 obrigatório).</summary>
    private static async Task<Guid> CreateMatchAsync(HttpClient client, string token)
    {
        using var response = await SendAsync(client, HttpMethod.Post, MatchesPath, ValidBody(), token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        object? body,
        string? token)
    {
        var request = new HttpRequestMessage(method, path);

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request);
    }

    /// <summary>
    /// Força <c>MatchOccurrence.StartsAt</c> para o passado direto no banco
    /// (a validação de "startsAt no futuro" só roda na criação, plano Fatia 2).
    /// </summary>
    private static async Task MoveOccurrenceStartToPastAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        var past = DateTimeOffset.UtcNow.AddHours(-1);
        var updated = await db.Set<MatchOccurrence>()
            .Where(o => o.MatchId == matchId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.StartsAt, past));

        Assert.Equal(1, updated);
    }

    private static async Task AssertStoredNameAsync(WebApplicationFactory<Program> factory, Guid matchId, string expectedName)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var match = await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
        Assert.Equal(expectedName, match.Name);
    }
}
