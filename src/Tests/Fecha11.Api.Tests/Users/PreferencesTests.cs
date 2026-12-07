using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Users.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Users;

/// <summary>
/// Testes da Fatia 2 da spec 0005 (`.plans/0005-user-profile-preferences-plan.md`):
/// <c>GET</c>/<c>PUT /api/v1/me/preferences</c> (R4, R5). Contra Postgres real,
/// mesmo padrão de <c>ProfileTests</c>: usuário registrado e verificado pelo
/// fluxo real, access token obtido pelo login.
/// </summary>
public sealed class PreferencesTests
{
    private const string RegisterPath = "/api/v1/auth/register";
    private const string ConfirmPath = "/api/v1/auth/confirm-email";
    private const string LoginPath = "/api/v1/auth/login";
    private const string PreferencesPath = "/api/v1/me/preferences";

    private const string ValidFullName = "Rafael Mendes";

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    /// <summary>Registra, confirma o e-mail pelo fluxo real e devolve o id e um access token válido.</summary>
    private static async Task<(Guid UserId, string AccessToken)> RegisterVerifyAndLoginAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string fullName,
        string email)
    {
        using var register = await client.PostAsJsonAsync(RegisterPath, new
        {
            fullName,
            email,
            password = ValidPassword,
            passwordConfirmation = ValidPassword,
        });
        Assert.Equal(HttpStatusCode.Created, register.StatusCode);

        using var registerBody = await register.Content.ReadFromJsonAsync<JsonDocument>();
        var userId = Guid.Parse(registerBody!.RootElement.GetProperty("id").GetString()!);

        await RunSendVerificationJobAsync(factory, userId);
        var (_, token) = ParseLink(GetLastLink(factory, email));

        using var confirm = await client.PostAsJsonAsync(ConfirmPath, new { userId, token });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        using var login = await client.PostAsJsonAsync(LoginPath, new { email, password = ValidPassword });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        using var loginBody = await login.Content.ReadFromJsonAsync<JsonDocument>();
        var accessToken = loginBody!.RootElement.GetProperty("accessToken").GetString()!;
        return (userId, accessToken);
    }

    private static async Task<HttpResponseMessage> GetPreferencesAsync(HttpClient client, string? accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, PreferencesPath);
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> PutPreferencesAsync(HttpClient client, string? accessToken, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, PreferencesPath)
        {
            Content = JsonContent.Create(body),
        };
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return await client.SendAsync(request);
    }

    /// <summary>
    /// Corpo válido de <c>PUT /api/v1/me/preferences</c>; chaves em camelCase,
    /// listas de enum como nomes (strings), como o contrato JSON.
    /// </summary>
    private static Dictionary<string, object?> ValidPreferencesBody(
        string[]? sports = null,
        int? minAge = 18,
        int? maxAge = 35) => new()
        {
            ["preferredSportCategories"] = sports ?? new[] { "Futsal", "Society" },
            ["preferredCompetitionLevels"] = new[] { "Recreativo", "Rachao" },
            ["minPreferredAge"] = minAge,
            ["maxPreferredAge"] = maxAge,
            ["maxDistanceKm"] = 15,
            ["availableWeekdays"] = new[] { "Sunday", "Wednesday" },
            ["preferredTimesOfDay"] = new[] { "Manha", "Noite" },
        };

    private static async Task<JsonDocument> ReadBodyAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static string[] ReadStringArray(JsonElement parent, string property) =>
        parent.GetProperty(property).EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static void AssertFieldError(JsonDocument problem, string field)
    {
        Assert.True(problem.RootElement.TryGetProperty("errors", out var errors), "ProblemDetails sem 'errors'.");
        var found = errors.EnumerateObject().Any(p => string.Equals(p.Name, field, StringComparison.OrdinalIgnoreCase));
        Assert.True(found, $"Erro de validação esperado para o campo '{field}'.");
    }

    /// <summary>Quantas linhas de <c>UserPreferences</c> existem para o usuário (leitura direta do banco de teste).</summary>
    private static async Task<int> CountPreferenceRowsAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<UserPreference>().AsNoTracking().CountAsync(p => p.Id == userId);
    }

    // ---------------------------------------------------------------------
    // R4 — GET antes de qualquer PUT: 200, arrays vazios (nunca null), escalares
    // nulos, e nenhuma linha criada como efeito colateral da leitura.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Get_preferences_for_user_without_saved_preferences_returns_200_with_empty_defaults_and_no_row()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("prefs-empty");

        try
        {
            var (userId, accessToken) = await RegisterVerifyAndLoginAsync(factory, client, ValidFullName, email);

            using var response = await GetPreferencesAsync(client, accessToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await ReadBodyAsync(response);
            var root = body.RootElement;

            Assert.Equal(userId.ToString(), root.GetProperty("id").GetString());
            Assert.Empty(ReadStringArray(root, "preferredSportCategories"));
            Assert.Empty(ReadStringArray(root, "preferredCompetitionLevels"));
            Assert.Empty(ReadStringArray(root, "availableWeekdays"));
            Assert.Empty(ReadStringArray(root, "preferredTimesOfDay"));
            Assert.Equal(JsonValueKind.Null, root.GetProperty("minPreferredAge").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("maxPreferredAge").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("maxDistanceKm").ValueKind);

            // A leitura não cria linha: só o PUT faz upsert.
            Assert.Equal(0, await CountPreferenceRowsAsync(factory, userId));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R4 — PUT válido persiste; GET reflete; enums saem como NOMES (não números),
    // inclusive DayOfWeek ("Sunday", não "0").
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Put_valid_preferences_persists_and_get_returns_enum_names()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("prefs-put");

        try
        {
            var (userId, accessToken) = await RegisterVerifyAndLoginAsync(factory, client, ValidFullName, email);

            using (var put = await PutPreferencesAsync(client, accessToken, ValidPreferencesBody()))
            {
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
                using var putBody = await ReadBodyAsync(put);
                AssertExpectedPreferences(putBody.RootElement, userId);
            }

            using var get = await GetPreferencesAsync(client, accessToken);
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            using var getBody = await ReadBodyAsync(get);
            AssertExpectedPreferences(getBody.RootElement, userId);

            Assert.Equal(1, await CountPreferenceRowsAsync(factory, userId));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    private static void AssertExpectedPreferences(JsonElement root, Guid userId)
    {
        Assert.Equal(userId.ToString(), root.GetProperty("id").GetString());
        Assert.Equal(new[] { "Futsal", "Society" }, ReadStringArray(root, "preferredSportCategories"));
        Assert.Equal(new[] { "Recreativo", "Rachao" }, ReadStringArray(root, "preferredCompetitionLevels"));
        Assert.Equal(18, root.GetProperty("minPreferredAge").GetInt32());
        Assert.Equal(35, root.GetProperty("maxPreferredAge").GetInt32());
        Assert.Equal(15, root.GetProperty("maxDistanceKm").GetInt32());
        Assert.Equal(new[] { "Sunday", "Wednesday" }, ReadStringArray(root, "availableWeekdays"));
        Assert.Equal(new[] { "Manha", "Noite" }, ReadStringArray(root, "preferredTimesOfDay"));
    }

    // ---------------------------------------------------------------------
    // R4 — upsert: segundo PUT substitui o conjunto inteiro (listas vazias e
    // escalares nulos limpam os valores anteriores). Continua 1 linha só.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Second_put_replaces_whole_set_including_clearing_with_empty_and_null()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("prefs-replace");

        try
        {
            var (userId, accessToken) = await RegisterVerifyAndLoginAsync(factory, client, ValidFullName, email);

            using (var first = await PutPreferencesAsync(client, accessToken, ValidPreferencesBody()))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            var cleared = new Dictionary<string, object?>
            {
                ["preferredSportCategories"] = Array.Empty<string>(),
                ["preferredCompetitionLevels"] = Array.Empty<string>(),
                ["minPreferredAge"] = null,
                ["maxPreferredAge"] = null,
                ["maxDistanceKm"] = null,
                ["availableWeekdays"] = Array.Empty<string>(),
                ["preferredTimesOfDay"] = new[] { "Tarde" },
            };

            using (var second = await PutPreferencesAsync(client, accessToken, cleared))
            {
                Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            }

            using var get = await GetPreferencesAsync(client, accessToken);
            using var body = await ReadBodyAsync(get);
            var root = body.RootElement;
            Assert.Empty(ReadStringArray(root, "preferredSportCategories"));
            Assert.Empty(ReadStringArray(root, "preferredCompetitionLevels"));
            Assert.Empty(ReadStringArray(root, "availableWeekdays"));
            Assert.Equal(new[] { "Tarde" }, ReadStringArray(root, "preferredTimesOfDay"));
            Assert.Equal(JsonValueKind.Null, root.GetProperty("minPreferredAge").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("maxPreferredAge").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("maxDistanceKm").ValueKind);

            Assert.Equal(1, await CountPreferenceRowsAsync(factory, userId));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R4 — duplicatas em lista de enum são removidas silenciosamente (200), e o
    // que volta/persiste não tem repetição (primeira ocorrência preservada).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Duplicate_enum_values_are_silently_deduplicated()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("prefs-dedupe");

        try
        {
            var (_, accessToken) = await RegisterVerifyAndLoginAsync(factory, client, ValidFullName, email);

            var body = ValidPreferencesBody(sports: ["Futsal", "Futsal", "Society"]);
            body["availableWeekdays"] = new[] { "Sunday", "Sunday", "Sunday" };

            using (var put = await PutPreferencesAsync(client, accessToken, body))
            {
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
                using var putBody = await ReadBodyAsync(put);
                Assert.Equal(new[] { "Futsal", "Society" }, ReadStringArray(putBody.RootElement, "preferredSportCategories"));
                Assert.Equal(new[] { "Sunday" }, ReadStringArray(putBody.RootElement, "availableWeekdays"));
            }

            using var get = await GetPreferencesAsync(client, accessToken);
            using var getBody = await ReadBodyAsync(get);
            Assert.Equal(new[] { "Futsal", "Society" }, ReadStringArray(getBody.RootElement, "preferredSportCategories"));
            Assert.Equal(new[] { "Sunday" }, ReadStringArray(getBody.RootElement, "availableWeekdays"));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R4 — validação: cada caso devolve 400 com erro no campo certo e NADA é
    // persistido (um PUT válido prévio é o baseline; o PUT inválido também
    // altera outro campo válido, para provar que ele não foi gravado).
    // Inclui o contrato estrito de nomes de enum: "0" (número que bateria com
    // DayOfWeek.Sunday) e "sunday" (caixa errada) devem ser rejeitados.
    // ---------------------------------------------------------------------
    [Theory]
    [InlineData("minPreferredAge", "-1")]
    [InlineData("minPreferredAge", "121")]
    [InlineData("maxPreferredAge", "-1")]
    [InlineData("maxPreferredAge", "121")]
    [InlineData("maxDistanceKm", "0")]
    [InlineData("maxDistanceKm", "501")]
    [InlineData("preferredSportCategories", "[\"Invalid\"]")]
    [InlineData("preferredSportCategories", "[\"Futsal\", \"Quadra\"]")]
    [InlineData("preferredSportCategories", "[\"futsal\"]")]
    [InlineData("preferredCompetitionLevels", "[\"Profissional\"]")]
    [InlineData("preferredCompetitionLevels", "[\"1\"]")]
    [InlineData("availableWeekdays", "[\"Funday\"]")]
    [InlineData("availableWeekdays", "[\"0\"]")]          // número que bateria com Sunday: deve ser rejeitado
    [InlineData("availableWeekdays", "[\"sunday\"]")]     // caixa diferente do nome do enum: rejeitado
    [InlineData("availableWeekdays", "[\"Sunday\", \"3\"]")] // um valor numérico no meio também invalida o campo
    [InlineData("preferredTimesOfDay", "[\"Madrugada\"]")]
    [InlineData("preferredTimesOfDay", "[\"2\"]")]
    public async Task Invalid_value_returns_400_with_field_error_and_persists_nothing(string field, string rawValue)
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("prefs-invalid");

        try
        {
            var (_, accessToken) = await RegisterVerifyAndLoginAsync(factory, client, ValidFullName, email);

            // Baseline salvo com valores válidos.
            using (var baseline = await PutPreferencesAsync(client, accessToken, ValidPreferencesBody()))
            {
                Assert.Equal(HttpStatusCode.OK, baseline.StatusCode);
            }

            // PUT inválido: altera um campo válido (horários) e o campo inválido.
            var invalid = ValidPreferencesBody();
            invalid["preferredTimesOfDay"] = new[] { "Tarde" };
            invalid[field] = ParseRaw(rawValue);

            using var rejected = await PutPreferencesAsync(client, accessToken, invalid);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);

            using (var problem = await ReadBodyAsync(rejected))
            {
                AssertFieldError(problem, field);
            }

            // Nada persistido: GET ainda mostra o baseline.
            using var get = await GetPreferencesAsync(client, accessToken);
            using var getBody = await ReadBodyAsync(get);
            Assert.Equal(new[] { "Manha", "Noite" }, ReadStringArray(getBody.RootElement, "preferredTimesOfDay"));
            Assert.Equal(new[] { "Futsal", "Society" }, ReadStringArray(getBody.RootElement, "preferredSportCategories"));
            Assert.Equal(new[] { "Sunday", "Wednesday" }, ReadStringArray(getBody.RootElement, "availableWeekdays"));
            Assert.Equal(18, getBody.RootElement.GetProperty("minPreferredAge").GetInt32());
            Assert.Equal(35, getBody.RootElement.GetProperty("maxPreferredAge").GetInt32());
            Assert.Equal(15, getBody.RootElement.GetProperty("maxDistanceKm").GetInt32());
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    /// <summary>Faixa etária invertida (min &gt; max) é rejeitada no campo <c>maxPreferredAge</c>, nada persistido.</summary>
    [Fact]
    public async Task Age_range_with_min_greater_than_max_returns_400_and_persists_nothing()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("prefs-age-range");

        try
        {
            var (_, accessToken) = await RegisterVerifyAndLoginAsync(factory, client, ValidFullName, email);

            using (var baseline = await PutPreferencesAsync(client, accessToken, ValidPreferencesBody()))
            {
                Assert.Equal(HttpStatusCode.OK, baseline.StatusCode);
            }

            var inverted = ValidPreferencesBody(minAge: 40, maxAge: 25);

            using var rejected = await PutPreferencesAsync(client, accessToken, inverted);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            using (var problem = await ReadBodyAsync(rejected))
            {
                AssertFieldError(problem, "maxPreferredAge");
            }

            using var get = await GetPreferencesAsync(client, accessToken);
            using var getBody = await ReadBodyAsync(get);
            Assert.Equal(18, getBody.RootElement.GetProperty("minPreferredAge").GetInt32());
            Assert.Equal(35, getBody.RootElement.GetProperty("maxPreferredAge").GetInt32());
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    /// <summary>Converte um literal JSON de teste (string, número ou array) no valor enviado no corpo.</summary>
    private static JsonElement ParseRaw(string raw) => JsonSerializer.Deserialize<JsonElement>(raw);

    // ---------------------------------------------------------------------
    // R5 — isolamento: o token de A só lê/edita as preferências de A. Não há
    // parâmetro de userId na rota; o alvo é sempre o claim do token.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task User_a_cannot_read_or_edit_user_b_preferences()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var emailA = UniqueEmail("prefs-iso-a");
        var emailB = UniqueEmail("prefs-iso-b");

        try
        {
            var (userA, tokenA) = await RegisterVerifyAndLoginAsync(factory, client, "Ana Segredo", emailA);
            var (userB, tokenB) = await RegisterVerifyAndLoginAsync(factory, client, "Bruno Outro", emailB);

            // A salva as próprias preferências.
            using (var putA = await PutPreferencesAsync(client, tokenA, ValidPreferencesBody(sports: ["Campo"])))
            {
                Assert.Equal(HttpStatusCode.OK, putA.StatusCode);
            }

            // B nunca vê as de A: GET com token de B devolve o id de B e nenhuma preferência.
            using (var getB = await GetPreferencesAsync(client, tokenB))
            {
                using var bodyB = await ReadBodyAsync(getB);
                Assert.Equal(userB.ToString(), bodyB.RootElement.GetProperty("id").GetString());
                Assert.Empty(ReadStringArray(bodyB.RootElement, "preferredSportCategories"));
                Assert.Equal(JsonValueKind.Null, bodyB.RootElement.GetProperty("minPreferredAge").ValueKind);
            }

            // B edita as próprias preferências; isso não pode tocar as de A.
            using (var putB = await PutPreferencesAsync(client, tokenB, ValidPreferencesBody(sports: ["Futsal"], minAge: 50, maxAge: 60)))
            {
                Assert.Equal(HttpStatusCode.OK, putB.StatusCode);
                using var bodyPutB = await ReadBodyAsync(putB);
                Assert.Equal(userB.ToString(), bodyPutB.RootElement.GetProperty("id").GetString());
                Assert.Equal(new[] { "Futsal" }, ReadStringArray(bodyPutB.RootElement, "preferredSportCategories"));
            }

            // A continua com as próprias preferências, intocadas por B.
            using (var getA = await GetPreferencesAsync(client, tokenA))
            {
                using var bodyA = await ReadBodyAsync(getA);
                Assert.Equal(userA.ToString(), bodyA.RootElement.GetProperty("id").GetString());
                Assert.Equal(new[] { "Campo" }, ReadStringArray(bodyA.RootElement, "preferredSportCategories"));
                Assert.Equal(18, bodyA.RootElement.GetProperty("minPreferredAge").GetInt32());
                Assert.Equal(35, bodyA.RootElement.GetProperty("maxPreferredAge").GetInt32());
            }

            // Uma linha por usuário, cada uma com o seu dono.
            Assert.Equal(1, await CountPreferenceRowsAsync(factory, userA));
            Assert.Equal(1, await CountPreferenceRowsAsync(factory, userB));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, emailA, emailB);
        }
    }

    // ---------------------------------------------------------------------
    // Sem autenticação: 401 nos dois endpoints.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Unauthenticated_get_and_put_preferences_return_401()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();

        using (var get = await GetPreferencesAsync(client, accessToken: null))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);
        }

        using (var put = await PutPreferencesAsync(client, accessToken: null, ValidPreferencesBody()))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, put.StatusCode);
        }
    }
}
