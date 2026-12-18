using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Users.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Fatias 1a e 1b da spec 0009 (<c>.plans/0009-match-details-plan.md</c>):
/// <c>GET /api/v1/matches/{id}</c> (detalhes, localização aproximada,
/// <c>distanceKm</c> opcional, 404/410, 401/403) e
/// <c>GET /api/v1/matches/{id}/preview</c> (prévia anônima com rate limit
/// <c>MatchPreview</c>). Contra Postgres real.
///
/// Fixtures entram direto via <see cref="Fecha11DbContext"/> (com
/// <see cref="FixtureLocation"/>, que traz rua e CEP de propósito, para provar
/// que nunca vazam). Coordenadas: a referência é a Av. Paulista (MASP); o Largo
/// da Batata fica a ≈ 3,755 km dela (tolerância ±0,5 km, mesma do teste de
/// listagem por localização).
/// </summary>
public sealed class MatchDetailsTests
{
    private static readonly DateTimeOffset StartsAt = new(DateTime.UtcNow.Date.AddDays(45).AddHours(20), TimeSpan.Zero);

    private const double RefLat = -23.561414;
    private const double RefLng = -46.655881;
    private const double BatataLat = -23.567600;
    private const double BatataLng = -46.692100;
    private const double ExpectedBatataKm = 3.755;
    private const double DistanceToleranceKm = 0.5;

    /// <summary>Descrição com texto identificável, para provar que o preview não a devolve.</summary>
    private const string SecretDescription = "Descricao-exclusiva-do-detalhe-9731";

    private const string FixtureStreet = "Rua Augusta, 123";
    private const string FixtureZip = "01305000";

    private static readonly string[] ExpectedDetailFields =
    [
        "matchId", "occurrenceId", "name", "description", "sportCategoryId", "competitionLevelId",
        "minAge", "maxAge", "isFree", "pricePerParticipant", "shareCode", "approvalMode", "additionalInstructions",
        "startsAt", "endsAt", "totalCapacity", "minimumPlayers", "availableSlots", "confirmedCount",
        "myReservationStatus", "myReservationId", "isOrganizer", "myLastOutcome", "occurrenceStatus",
        "organizerDisplayName", "neighborhood", "city", "state", "address", "distanceKm",
        "coverImageUrl", "coverImageSource", // spec 0015: origem da capa, só nos detalhes
        "organizerRating", // spec 0021: nota agregada do organizador (null sem avaliações)
        "confirmedParticipants", // spec 0034: escalação com fotos (só photoUrl/isMe; sem id nem nome)
        "placeImageUsed", // spec 0015: só o organizador vê true (uma foto do Google por partida)
        "prefilledSlots", // spec 0033: só para o organizador (null para os demais)
        "myPaymentStatus", // spec 0028: pagamento do próprio usuário (null fora de reserva confirmada em partida paga)
        // Spec 0013 (R4): lista de ocorrências e contagem, sempre presentes (1 item na partida única).
        "occurrenceCount", "occurrences",
    ];

    private static readonly string[] ForbiddenDetailKeys =
    [
        "organizerId", "latitude", "longitude", "coordinates", "addressStreet", "addressZipCode", "email", "phone",
    ];

    private const string FallbackCover = "/brand/match-cover-fallback.svg";

    // ---------------------------------------------------------------------
    // GET /{id} — campos, privacidade e nome do organizador.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Details_returns_all_fields_with_correct_values_and_no_sensitive_data()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-details-fields");

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, occurrenceId) = await InsertMatchAsync(factory, organizerId, new MatchFixture
            {
                Name = "Pelada de Detalhes",
                Description = SecretDescription,
                SportCategoryId = "Society",
                CompetitionLevelId = "Rachao",
                MinAge = 18,
                MaxAge = 40,
                IsFree = false,
                PricePerParticipant = 25.50m,
                ApprovalMode = MatchApprovalMode.Automatic,
                AdditionalInstructions = "Chegar 15 min antes",
                TotalCapacity = 12,
                MinimumPlayers = 6,
            });

            using var response = await GetDetailsAsync(client, token, matchId);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var raw = await response.Content.ReadAsStringAsync();
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;

            Assert.Equal(ExpectedDetailFields.OrderBy(x => x).ToArray(), root.EnumerateObject().Select(p => p.Name).OrderBy(x => x).ToArray());

            Assert.Equal(matchId, root.GetProperty("matchId").GetGuid());
            Assert.Equal(occurrenceId, root.GetProperty("occurrenceId").GetGuid());
            Assert.Equal("Pelada de Detalhes", root.GetProperty("name").GetString());
            Assert.Equal(SecretDescription, root.GetProperty("description").GetString());
            Assert.Equal("Society", root.GetProperty("sportCategoryId").GetString());
            Assert.Equal("Rachao", root.GetProperty("competitionLevelId").GetString());
            Assert.Equal(18, root.GetProperty("minAge").GetInt32());
            Assert.Equal(40, root.GetProperty("maxAge").GetInt32());
            Assert.False(root.GetProperty("isFree").GetBoolean());
            Assert.Equal(25.50m, root.GetProperty("pricePerParticipant").GetDecimal());
            Assert.Equal("Automatic", root.GetProperty("approvalMode").GetString());
            Assert.Equal("Chegar 15 min antes", root.GetProperty("additionalInstructions").GetString());
            Assert.Equal(StartsAt, root.GetProperty("startsAt").GetDateTimeOffset());
            Assert.Equal(StartsAt.AddHours(2), root.GetProperty("endsAt").GetDateTimeOffset());
            Assert.Equal(12, root.GetProperty("totalCapacity").GetInt32());
            Assert.Equal(6, root.GetProperty("minimumPlayers").GetInt32());
            // Sem reservas na fixture: vagas reais = TotalCapacity - ConfirmedCount (0010, R11).
            Assert.Equal(12, root.GetProperty("availableSlots").GetInt32());
            Assert.Equal(0, root.GetProperty("confirmedCount").GetInt32());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationStatus").ValueKind);
            // Organizador sem reserva própria na fixture (spec 0011, 1c): isOrganizer true, sem id nem desfecho.
            Assert.True(root.GetProperty("isOrganizer").GetBoolean());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationId").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("myLastOutcome").ValueKind);
            Assert.Equal("Consolação", root.GetProperty("neighborhood").GetString());
            Assert.Equal("São Paulo", root.GetProperty("city").GetString());
            Assert.Equal("SP", root.GetProperty("state").GetString());
            Assert.Equal(FallbackCover, root.GetProperty("coverImageUrl").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("distanceKm").ValueKind);

            // Organizador vê o endereço completo (0010 R10): rua e CEP entram só dentro de "address".
            var address = root.GetProperty("address");
            Assert.Equal(JsonValueKind.Object, address.ValueKind);
            Assert.Equal(FixtureStreet, address.GetProperty("street").GetString());
            Assert.Equal(FixtureZip, address.GetProperty("zipCode").GetString());

            // Privacidade: nada de coordenadas, e-mail, OrganizerId ou telefone no corpo bruto.
            Assert.DoesNotContain(organizerId.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(email, raw, StringComparison.OrdinalIgnoreCase);

            var lowered = raw.ToLowerInvariant();
            Assert.DoesNotContain("\"latitude\"", lowered);
            Assert.DoesNotContain("\"longitude\"", lowered);
            Assert.DoesNotContain("coordinates", lowered);
            Assert.DoesNotContain("organizerid", lowered);
            Assert.DoesNotContain("addressstreet", lowered);
            Assert.DoesNotContain("addresszipcode", lowered);

            foreach (var forbidden in ForbiddenDetailKeys)
            {
                Assert.False(root.TryGetProperty(forbidden, out _), $"Campo proibido '{forbidden}' presente na resposta.");
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Organizer_display_name_uses_first_name_and_last_initial()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-details-name");

        try
        {
            var (organizerId, token) = await CreateVerifiedUserWithNameAsync(factory, client, email, "Rafael Mendes Silva");
            var (matchId, _) = await InsertMatchAsync(factory, organizerId, new MatchFixture());

            using var response = await GetDetailsAsync(client, token, matchId);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("Rafael S.", json.RootElement.GetProperty("organizerDisplayName").GetString());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Organizer_without_profile_falls_back_to_generic_name()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-details-noprofile");

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, _) = await InsertMatchAsync(factory, organizerId, new MatchFixture());

            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Set<UserProfile>().Where(profile => profile.Id == organizerId).ExecuteDeleteAsync();
            }

            using var response = await GetDetailsAsync(client, token, matchId);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("Organizador", json.RootElement.GetProperty("organizerDisplayName").GetString());
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // distanceKm: valor real arredondado, ou null (nunca 400) sem coordenada válida.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Distance_with_valid_coordinates_is_real_and_rounded_to_one_decimal()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-details-dist");

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, _) = await InsertMatchAsync(factory, organizerId, new MatchFixture { At = (BatataLat, BatataLng) });

            using var response = await GetDetailsAsync(client, token, matchId, $"latitude={Inv(RefLat)}&longitude={Inv(RefLng)}");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var distance = json.RootElement.GetProperty("distanceKm").GetDouble();

            Assert.InRange(distance, ExpectedBatataKm - DistanceToleranceKm, ExpectedBatataKm + DistanceToleranceKm);
            // Arredondado a 1 casa decimal no back (D6): o valor já chega sem as demais casas.
            Assert.Equal(Math.Round(distance, 1, MidpointRounding.AwayFromZero), distance);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Distance_is_null_and_never_400_when_location_is_absent_partial_or_invalid()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-details-nodist");

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, _) = await InsertMatchAsync(factory, organizerId, new MatchFixture { At = (BatataLat, BatataLng) });

            var queries = new[]
            {
                "",
                $"latitude={Inv(RefLat)}",
                $"longitude={Inv(RefLng)}",
                $"latitude={Inv(RefLat)}&longitude=abc",
                $"latitude={Inv(RefLat)}&longitude=181",
                "latitude=91&longitude=" + Inv(RefLng),
                "latitude=NaN&longitude=" + Inv(RefLng),
                "latitude=Infinity&longitude=" + Inv(RefLng),
                $"latitude={Inv(RefLat)}&longitude=-Infinity",
                "latitude=1e400&longitude=" + Inv(RefLng),
                "latitude=" + Uri.EscapeDataString("-23,561414") + "&longitude=" + Uri.EscapeDataString("-46,655881"),
                "latitude=&longitude=",
            };

            foreach (var query in queries)
            {
                using var response = await GetDetailsAsync(client, token, matchId, query);

                Assert.True(response.StatusCode == HttpStatusCode.OK, $"query '{query}' deveria ser 200, veio {(int)response.StatusCode}.");
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("distanceKm").ValueKind);
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 404 / 410 / 401 / 403.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Unknown_id_returns_404_match_not_found()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-details-404");

        try
        {
            var (_, token) = await CreateVerifiedUserAsync(factory, client, email);

            using var response = await GetDetailsAsync(client, token, Guid.NewGuid());

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("https://fecha11.app/errors/match-not-found", await ReadProblemTypeAsync(response));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancelled_match_returns_410_match_cancelled()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-details-410");

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, _) = await InsertMatchAsync(factory, organizerId, new MatchFixture { Status = MatchStatus.Cancelled });

            using var response = await GetDetailsAsync(client, token, matchId);

            Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
            var type = await ReadProblemTypeAsync(response);
            Assert.NotNull(type);
            Assert.EndsWith("/match-cancelled", type);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Details_without_token_returns_401()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-details-401");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, _) = await InsertMatchAsync(factory, organizerId, new MatchFixture());

            using var response = await client.GetAsync($"{MatchesPath}/{matchId}");

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Details_for_unverified_user_returns_403_email_not_verified()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var verifiedEmail = UniqueEmail("match-details-owner");
        var unverifiedEmail = UniqueEmail("match-details-unver");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, verifiedEmail);
            var (matchId, _) = await InsertMatchAsync(factory, organizerId, new MatchFixture());

            var unverifiedId = await RegisterAsync(client, unverifiedEmail);
            var unverifiedToken = SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);

            using var response = await GetDetailsAsync(client, unverifiedToken, matchId);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("https://fecha11.app/errors/email-not-verified", await ReadProblemTypeAsync(response));
        }
        finally
        {
            await CleanupAsync(factory, verifiedEmail);
            await CleanupAsync(factory, unverifiedEmail);
        }
    }

    // ---------------------------------------------------------------------
    // GET /{id}/preview — anônimo, só 4 campos.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Preview_without_token_returns_exactly_four_fields_and_no_sensitive_data()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-preview-ok");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserWithNameAsync(factory, client, email, "Rafael Mendes Silva");
            var (matchId, _) = await InsertMatchAsync(factory, organizerId, new MatchFixture
            {
                Name = "Pelada da Previa",
                Description = SecretDescription,
                SportCategoryId = "Futsal",
                At = (BatataLat, BatataLng),
            });

            using var response = await client.GetAsync($"{MatchesPath}/{matchId}/preview");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var raw = await response.Content.ReadAsStringAsync();
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;

            Assert.Equal(new[] { "coverImageUrl", "name", "sportCategoryId", "startsAt" }, root.EnumerateObject().Select(p => p.Name).OrderBy(x => x).ToArray());
            Assert.Equal("Pelada da Previa", root.GetProperty("name").GetString());
            Assert.Equal("Futsal", root.GetProperty("sportCategoryId").GetString());
            Assert.Equal(StartsAt, root.GetProperty("startsAt").GetDateTimeOffset());
            Assert.Equal(FallbackCover, root.GetProperty("coverImageUrl").GetString());

            Assert.DoesNotContain(SecretDescription, raw);
            Assert.DoesNotContain("Rafael", raw);
            Assert.DoesNotContain("Consolação", raw);
            Assert.DoesNotContain("Rua Augusta", raw);
            Assert.DoesNotContain(FixtureZip, raw);
            Assert.DoesNotContain(organizerId.ToString(), raw, StringComparison.OrdinalIgnoreCase);

            var lowered = raw.ToLowerInvariant();
            foreach (var forbidden in new[] { "description", "organizer", "neighborhood", "distance", "address", "latitude", "longitude", "coordinates", "city", "state", "minage", "price", "approvalmode", "totalcapacity" })
            {
                Assert.DoesNotContain(forbidden, lowered);
            }
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Preview_for_unknown_and_cancelled_return_identical_404()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-preview-404");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (cancelledId, _) = await InsertMatchAsync(factory, organizerId, new MatchFixture { Status = MatchStatus.Cancelled });

            using var unknown = await client.GetAsync($"{MatchesPath}/{Guid.NewGuid()}/preview");
            using var cancelled = await client.GetAsync($"{MatchesPath}/{cancelledId}/preview");

            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, cancelled.StatusCode);

            // Corpo idêntico, exceto o traceId (único campo por requisição).
            Assert.Equal(
                NormalizeProblem(await unknown.Content.ReadAsStringAsync()),
                NormalizeProblem(await cancelled.Content.ReadAsStringAsync()));
            Assert.Equal("https://fecha11.app/errors/match-not-found", await ReadProblemTypeAsync(cancelled));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Preview_rate_limit_returns_429_when_limit_is_exceeded()
    {
        await using var factory = new PreviewLimitFactory(permitLimit: 2);
        using var client = factory.CreateClient();
        var email = UniqueEmail("match-preview-429");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, email);
            var (matchId, _) = await InsertMatchAsync(factory, organizerId, new MatchFixture());

            for (var attempt = 1; attempt <= 2; attempt++)
            {
                using var ok = await client.GetAsync($"{MatchesPath}/{matchId}/preview");
                Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            }

            using var limited = await client.GetAsync($"{MatchesPath}/{matchId}/preview");
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
            Assert.Equal("https://fecha11.app/errors/too-many-requests", await ReadProblemTypeAsync(limited));
        }
        finally
        {
            await CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    private sealed class MatchFixture
    {
        public string Name { get; init; } = "Partida de detalhes";
        public string? Description { get; init; }
        public string SportCategoryId { get; init; } = "Futsal";
        public string CompetitionLevelId { get; init; } = "Recreativo";
        public int? MinAge { get; init; }
        public int? MaxAge { get; init; }
        public bool IsFree { get; init; } = true;
        public decimal? PricePerParticipant { get; init; }
        public MatchApprovalMode ApprovalMode { get; init; } = MatchApprovalMode.Manual;
        public string? AdditionalInstructions { get; init; }
        public int TotalCapacity { get; init; } = 10;
        public int MinimumPlayers { get; init; } = 1;
        public MatchStatus Status { get; init; } = MatchStatus.Active;
        public (double Lat, double Lng) At { get; init; } = (-23.5505, -46.6333);
    }

    /// <summary>
    /// Insere partida + localização (com rua e CEP, que nunca podem vazar) +
    /// ocorrência direto no banco. Devolve <c>(MatchId, OccurrenceId)</c>.
    /// </summary>
    private static async Task<(Guid MatchId, Guid OccurrenceId)> InsertMatchAsync(
        WebApplicationFactory<Program> factory,
        Guid organizerId,
        MatchFixture fixture)
    {
        var match = new Match
        {
            Id = Guid.NewGuid(),
            OrganizerId = organizerId,
            Name = fixture.Name,
            Description = fixture.Description,
            SportCategoryId = fixture.SportCategoryId,
            CompetitionLevelId = fixture.CompetitionLevelId,
            MinAge = fixture.MinAge,
            MaxAge = fixture.MaxAge,
            IsFree = fixture.IsFree,
            PricePerParticipant = fixture.PricePerParticipant,
            ApprovalMode = fixture.ApprovalMode,
            AdditionalInstructions = fixture.AdditionalInstructions,
            Status = fixture.Status,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        var occurrence = new MatchOccurrence
        {
            Id = Guid.NewGuid(),
            MatchId = match.Id,
            StartsAt = StartsAt,
            EndsAt = StartsAt.AddHours(2),
            TotalCapacity = fixture.TotalCapacity,
            MinimumPlayers = fixture.MinimumPlayers,
            Status = MatchOccurrenceStatus.Active,
        };

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Match>().Add(match);
        db.Set<MatchLocation>().Add(FixtureLocation(match.Id, fixture.At.Lat, fixture.At.Lng));
        db.Set<MatchOccurrence>().Add(occurrence);
        await db.SaveChangesAsync();

        return (match.Id, occurrence.Id);
    }

    private static Task<HttpResponseMessage> GetDetailsAsync(HttpClient client, string token, Guid matchId, string? query = null)
    {
        var url = $"{MatchesPath}/{matchId}" + (string.IsNullOrEmpty(query) ? "" : "?" + query);
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    /// <summary>Registra com nome completo escolhido e segue o fluxo real de verificação e login.</summary>
    private static async Task<(Guid UserId, string Token)> CreateVerifiedUserWithNameAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string email,
        string fullName)
    {
        using var register = await client.PostAsJsonAsync(RegisterPath, new
        {
            fullName,
            email,
            password = ValidPassword,
            passwordConfirmation = ValidPassword,
        });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);

        using var body = await register.Content.ReadFromJsonAsync<JsonDocument>();
        var userId = Guid.Parse(body!.RootElement.GetProperty("id").GetString()!);

        await RunSendVerificationJobAsync(factory, userId);
        var (_, verificationToken) = ParseLink(GetLastLink(factory, email));

        using var confirm = await client.PostAsJsonAsync(ConfirmPath, new { userId, token = verificationToken });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        using var login = await client.PostAsJsonAsync(LoginPath, new { email, password = ValidPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        using var loginBody = await login.Content.ReadFromJsonAsync<JsonDocument>();
        return (userId, loginBody!.RootElement.GetProperty("accessToken").GetString()!);
    }

    private static async Task<string?> ReadProblemTypeAsync(HttpResponseMessage response)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.TryGetProperty("type", out var type) ? type.GetString() : null;
    }

    /// <summary>Propriedades do problem details como texto, sem <c>traceId</c> (muda a cada requisição).</summary>
    private static string NormalizeProblem(string body)
    {
        using var json = JsonDocument.Parse(body);
        var parts = json.RootElement.EnumerateObject()
            .Where(p => p.Name != "traceId")
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => $"{p.Name}={p.Value.GetRawText()}");
        return string.Join("|", parts);
    }

    private static string Inv(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Host de integração com o limite de <c>MatchPreview</c> configurável (o appsettings de Development usa 1000).</summary>
    private sealed class PreviewLimitFactory(int permitLimit) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("Hangfire:StartServer", "false");
            builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
            builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
            builder.UseSetting("RateLimiting:MatchPreview:PermitLimit", permitLimit.ToString(CultureInfo.InvariantCulture));
        }
    }
}
