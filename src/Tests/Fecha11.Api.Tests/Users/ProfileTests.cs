using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Tests.Identity;
using Fecha11.Modules.Users.Presentation.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Users;

/// <summary>
/// Testes da Fatia 1 da spec 0005 (`.plans/0005-user-profile-preferences-plan.md`):
/// <c>GET</c>/<c>PUT /api/v1/me/profile</c> (R1, R2, R3, R5, R6). Contra Postgres
/// real, mesmo padrão de <c>ChangePasswordTests</c>: usuário registrado e
/// verificado pelo fluxo real, access token obtido pelo login.
/// </summary>
public sealed class ProfileTests
{
    private const string RegisterPath = "/api/v1/auth/register";
    private const string ConfirmPath = "/api/v1/auth/confirm-email";
    private const string LoginPath = "/api/v1/auth/login";
    private const string ProfilePath = "/api/v1/me/profile";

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

    private static async Task<HttpResponseMessage> GetProfileAsync(HttpClient client, string? accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ProfilePath);
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> PutProfileAsync(HttpClient client, string? accessToken, object body)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, ProfilePath)
        {
            Content = JsonContent.Create(body),
        };
        if (accessToken is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }

        return await client.SendAsync(request);
    }

    /// <summary>Corpo válido de <c>PUT /api/v1/me/profile</c>; chaves em camelCase, como o contrato JSON.</summary>
    private static Dictionary<string, object?> ValidProfileBody(string street = "Rua Original 100") => new()
    {
        ["birthDate"] = "1990-05-14",
        ["phone"] = "11987654321",
        ["addressStreet"] = street,
        ["addressCity"] = "Campinas",
        ["addressState"] = "SP",
        ["addressZipCode"] = "13010111",
    };

    private static async Task<JsonDocument> ReadBodyAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync());

    private static void AssertFieldError(JsonDocument problem, string field)
    {
        Assert.True(problem.RootElement.TryGetProperty("errors", out var errors), "ProblemDetails sem 'errors'.");
        var found = errors.EnumerateObject().Any(p => string.Equals(p.Name, field, StringComparison.OrdinalIgnoreCase));
        Assert.True(found, $"Erro de validação esperado para o campo '{field}'.");
    }

    // ---------------------------------------------------------------------
    // R1 / R6 — GET devolve os dados reais, displayName calculado e photoUrl null.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Get_profile_returns_200_with_real_name_computed_display_name_and_null_photo()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("profile-get");

        try
        {
            var (userId, accessToken) = await RegisterVerifyAndLoginAsync(factory, client, ValidFullName, email);

            using var response = await GetProfileAsync(client, accessToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var body = await ReadBodyAsync(response);
            var root = body.RootElement;

            Assert.Equal(userId.ToString(), root.GetProperty("id").GetString());
            Assert.Equal(ValidFullName, root.GetProperty("fullName").GetString());
            Assert.Equal("Rafael M.", root.GetProperty("displayName").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("photoUrl").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("birthDate").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("phone").ValueKind);
            Assert.Equal(JsonValueKind.Null, root.GetProperty("addressZipCode").ValueKind);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R2 — PUT com valores válidos persiste; GET subsequente reflete.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Put_valid_values_persists_and_subsequent_get_reflects_them()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("profile-put");

        try
        {
            var (_, accessToken) = await RegisterVerifyAndLoginAsync(factory, client, ValidFullName, email);

            // Telefone, CEP e UF em formatos aceitos na entrada: são normalizados na gravação.
            var body = new Dictionary<string, object?>
            {
                ["birthDate"] = "1990-05-14",
                ["phone"] = "(11) 98765-4321",
                ["addressStreet"] = "  Rua das Acácias, 42  ",
                ["addressCity"] = "São Paulo",
                ["addressState"] = "sp",
                ["addressZipCode"] = "01310-100",
            };

            using var put = await PutProfileAsync(client, accessToken, body);
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);

            using (var putBody = await ReadBodyAsync(put))
            {
                Assert.Equal("1990-05-14", putBody.RootElement.GetProperty("birthDate").GetString());
                Assert.Equal("11987654321", putBody.RootElement.GetProperty("phone").GetString());
                Assert.Equal("SP", putBody.RootElement.GetProperty("addressState").GetString());
                Assert.Equal("01310100", putBody.RootElement.GetProperty("addressZipCode").GetString());
                Assert.Equal("Rua das Acácias, 42", putBody.RootElement.GetProperty("addressStreet").GetString());
                Assert.Equal("São Paulo", putBody.RootElement.GetProperty("addressCity").GetString());
                Assert.Equal(JsonValueKind.Null, putBody.RootElement.GetProperty("photoUrl").ValueKind);
            }

            using var get = await GetProfileAsync(client, accessToken);
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);

            using var getBody = await ReadBodyAsync(get);
            Assert.Equal("1990-05-14", getBody.RootElement.GetProperty("birthDate").GetString());
            Assert.Equal("11987654321", getBody.RootElement.GetProperty("phone").GetString());
            Assert.Equal("Rua das Acácias, 42", getBody.RootElement.GetProperty("addressStreet").GetString());
            Assert.Equal("São Paulo", getBody.RootElement.GetProperty("addressCity").GetString());
            Assert.Equal("SP", getBody.RootElement.GetProperty("addressState").GetString());
            Assert.Equal("01310100", getBody.RootElement.GetProperty("addressZipCode").GetString());
            Assert.Equal("Rafael M.", getBody.RootElement.GetProperty("displayName").GetString());
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R3 — cada validação falha com 400 e erro no campo certo; nada é persistido
    // (o PUT inválido também altera outros campos válidos, para provar que
    // nem eles foram gravados).
    // ---------------------------------------------------------------------
    [Theory]
    [InlineData("addressZipCode", "1234")]     // CEP com menos de 8 dígitos
    [InlineData("addressZipCode", "123456789")] // CEP com mais de 8 dígitos
    [InlineData("phone", "123")]               // telefone curto demais
    [InlineData("phone", "119876543210")]      // telefone com 12 dígitos
    [InlineData("addressState", "XX")]         // UF inexistente
    [InlineData("birthDate", "FUTURE")]        // data de nascimento no futuro
    public async Task Invalid_field_returns_400_with_field_error_and_persists_nothing(string field, string invalidValue)
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("profile-invalid");

        try
        {
            var (_, accessToken) = await RegisterVerifyAndLoginAsync(factory, client, ValidFullName, email);

            // Baseline salvo com valores válidos.
            using (var baseline = await PutProfileAsync(client, accessToken, ValidProfileBody()))
            {
                Assert.Equal(HttpStatusCode.OK, baseline.StatusCode);
            }

            // PUT inválido: altera rua/cidade (válidas) e um campo inválido.
            var invalid = ValidProfileBody(street: "Rua Alterada 999");
            invalid["addressCity"] = "Outra Cidade";
            invalid[field] = invalidValue == "FUTURE"
                ? DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30).ToString("yyyy-MM-dd")
                : invalidValue;

            using var rejected = await PutProfileAsync(client, accessToken, invalid);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);

            using (var problem = await ReadBodyAsync(rejected))
            {
                var camelField = JsonNamingPolicy.CamelCase.ConvertName(field);
                AssertFieldError(problem, camelField);
            }

            // Nada persistido: GET ainda mostra o baseline.
            using var get = await GetProfileAsync(client, accessToken);
            using var getBody = await ReadBodyAsync(get);
            Assert.Equal("Rua Original 100", getBody.RootElement.GetProperty("addressStreet").GetString());
            Assert.Equal("Campinas", getBody.RootElement.GetProperty("addressCity").GetString());
            Assert.Equal("1990-05-14", getBody.RootElement.GetProperty("birthDate").GetString());
            Assert.Equal("11987654321", getBody.RootElement.GetProperty("phone").GetString());
            Assert.Equal("SP", getBody.RootElement.GetProperty("addressState").GetString());
            Assert.Equal("13010111", getBody.RootElement.GetProperty("addressZipCode").GetString());
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R5 — isolamento: o token de A só lê/edita o perfil de A.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task User_token_only_reads_and_edits_its_own_profile()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var emailA = UniqueEmail("profile-iso-a");
        var emailB = UniqueEmail("profile-iso-b");

        try
        {
            var (userA, tokenA) = await RegisterVerifyAndLoginAsync(factory, client, "Ana Souza", emailA);
            var (userB, tokenB) = await RegisterVerifyAndLoginAsync(factory, client, "Bruno Lima", emailB);

            // A preenche os próprios dados sensíveis.
            using (var putA = await PutProfileAsync(client, tokenA, ValidProfileBody(street: "Rua Segredo da Ana 7")))
            {
                Assert.Equal(HttpStatusCode.OK, putA.StatusCode);
            }

            // B lê o próprio perfil: vê o próprio id/nome e nenhum dado de A.
            using (var getB = await GetProfileAsync(client, tokenB))
            {
                Assert.Equal(HttpStatusCode.OK, getB.StatusCode);
                using var bodyB = await ReadBodyAsync(getB);
                Assert.Equal(userB.ToString(), bodyB.RootElement.GetProperty("id").GetString());
                Assert.Equal("Bruno L.", bodyB.RootElement.GetProperty("displayName").GetString());
                Assert.Equal(JsonValueKind.Null, bodyB.RootElement.GetProperty("phone").ValueKind);
                Assert.Equal(JsonValueKind.Null, bodyB.RootElement.GetProperty("addressStreet").ValueKind);
                Assert.Equal(JsonValueKind.Null, bodyB.RootElement.GetProperty("birthDate").ValueKind);
                Assert.DoesNotContain("Segredo da Ana", bodyB.RootElement.ToString());
                Assert.DoesNotContain(userA.ToString(), bodyB.RootElement.ToString());
            }

            // B edita o próprio perfil; isso não pode tocar o de A.
            using (var putB = await PutProfileAsync(client, tokenB, ValidProfileBody(street: "Rua do Bruno 9")))
            {
                Assert.Equal(HttpStatusCode.OK, putB.StatusCode);
                using var bodyPutB = await ReadBodyAsync(putB);
                Assert.Equal(userB.ToString(), bodyPutB.RootElement.GetProperty("id").GetString());
                Assert.Equal("Rua do Bruno 9", bodyPutB.RootElement.GetProperty("addressStreet").GetString());
            }

            // A continua com os próprios dados, intocados por B.
            using (var getA = await GetProfileAsync(client, tokenA))
            {
                using var bodyA = await ReadBodyAsync(getA);
                Assert.Equal(userA.ToString(), bodyA.RootElement.GetProperty("id").GetString());
                Assert.Equal("Rua Segredo da Ana 7", bodyA.RootElement.GetProperty("addressStreet").GetString());
                Assert.Equal("Ana S.", bodyA.RootElement.GetProperty("displayName").GetString());
            }
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, emailA, emailB);
        }
    }

    // ---------------------------------------------------------------------
    // PhotoUrl — somente leitura: nunca aceito no PUT, sempre null na resposta.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Photo_url_is_always_null_even_when_sent_in_put()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();
        var email = UniqueEmail("profile-photo");

        try
        {
            var (_, accessToken) = await RegisterVerifyAndLoginAsync(factory, client, ValidFullName, email);

            var body = ValidProfileBody();
            body["photoUrl"] = "https://exemplo.com/foto-injetada.png";

            using (var put = await PutProfileAsync(client, accessToken, body))
            {
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
                using var putBody = await ReadBodyAsync(put);
                Assert.Equal(JsonValueKind.Null, putBody.RootElement.GetProperty("photoUrl").ValueKind);
            }

            using var get = await GetProfileAsync(client, accessToken);
            using var getBody = await ReadBodyAsync(get);
            Assert.Equal(JsonValueKind.Null, getBody.RootElement.GetProperty("photoUrl").ValueKind);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    /// <summary>
    /// Garantia em tempo de compilação/contrato: nenhum request DTO desta
    /// fatia tem propriedade de foto, então o cliente não consegue gravar
    /// <c>PhotoUrl</c> nem por engano.
    /// </summary>
    [Fact]
    public void Update_request_contracts_have_no_photo_property()
    {
        var requestProperties = typeof(UpdateProfileRequest).GetProperties().Select(p => p.Name);
        var inputProperties = typeof(Fecha11.Modules.Users.Application.UpdateUserProfileInput).GetProperties().Select(p => p.Name);

        Assert.DoesNotContain("PhotoUrl", requestProperties);
        Assert.DoesNotContain("PhotoUrl", inputProperties);
    }

    // ---------------------------------------------------------------------
    // R5/PII — telefone, endereço e data de nascimento enviados num PUT nunca
    // aparecem em nenhuma linha de log capturada (mesmo mecanismo de
    // ChangePasswordTests: CapturingLoggerProvider com nível Trace).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Profile_pii_is_never_logged()
    {
        await using var factory = new ChangePasswordLogCapturingFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("profile-logs");

        const string Birth = "1988-03-17";
        const string PhoneDigits = "11955443322";
        const string PhoneFormatted = "(11) 95544-3322";
        const string Street = "Rua Sigilo Teste 4242";
        const string City = "Cidade Sigilo";
        const string ZipFormatted = "01310-100";
        const string ZipDigits = "01310100";

        try
        {
            var (_, accessToken) = await RegisterVerifyAndLoginAsync(factory, client, ValidFullName, email);

            var body = new Dictionary<string, object?>
            {
                ["birthDate"] = Birth,
                ["phone"] = PhoneFormatted,
                ["addressStreet"] = Street,
                ["addressCity"] = City,
                ["addressState"] = "SP",
                ["addressZipCode"] = ZipFormatted,
            };

            using (var put = await PutProfileAsync(client, accessToken, body))
            {
                Assert.Equal(HttpStatusCode.OK, put.StatusCode);
            }

            using (var get = await GetProfileAsync(client, accessToken))
            {
                Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            }

            var entries = factory.Logs.Entries;
            Assert.NotEmpty(entries);

            Assert.All(entries, line => Assert.DoesNotContain(Birth, line));
            Assert.All(entries, line => Assert.DoesNotContain(PhoneDigits, line));
            Assert.All(entries, line => Assert.DoesNotContain(PhoneFormatted, line));
            Assert.All(entries, line => Assert.DoesNotContain(Street, line));
            Assert.All(entries, line => Assert.DoesNotContain(City, line));
            Assert.All(entries, line => Assert.DoesNotContain(ZipFormatted, line));
            Assert.All(entries, line => Assert.DoesNotContain(ZipDigits, line));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Autenticação — sem token, os dois endpoints respondem 401.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Unauthenticated_get_and_put_profile_return_401()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = factory.CreateClient();

        using var get = await GetProfileAsync(client, accessToken: null);
        Assert.Equal(HttpStatusCode.Unauthorized, get.StatusCode);

        using var put = await PutProfileAsync(client, accessToken: null, ValidProfileBody());
        Assert.Equal(HttpStatusCode.Unauthorized, put.StatusCode);
    }
}
