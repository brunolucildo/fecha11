using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Identity;

/// <summary>
/// Fatia 2 da spec 0003 (`.plans/0003-login-session-protected-routes-plan.md`):
/// <c>POST /api/v1/auth/refresh</c> (rotação, cache de graça de 30s, detecção
/// de reuso por família, recusa por estado da conta) e
/// <c>POST /api/v1/auth/logout</c>, contra Postgres real. Cobre R4 e R5 da
/// spec 0003 e a decisão de rotação do ADR 0009 (item 5).
///
/// O cookie <c>fecha11_refresh</c> é lido do <c>Set-Cookie</c> da resposta e
/// reenviado manualmente no header <c>Cookie</c> (mesmo padrão de
/// <c>LoginTests</c>) — sem depender de um <c>CookieContainer</c> automático.
/// Nos casos de reuso fora da janela de graça, o estado é montado diretamente
/// no banco (sem esperar 30s reais), via <see cref="RefreshTokenHasher"/>.
/// </summary>
public sealed class RefreshSessionTests
{
    private const string RegisterPath = "/api/v1/auth/register";
    private const string ConfirmPath = "/api/v1/auth/confirm-email";
    private const string LoginPath = "/api/v1/auth/login";
    private const string RefreshPath = "/api/v1/auth/refresh";
    private const string LogoutPath = "/api/v1/auth/logout";
    private const string RefreshCookieName = "fecha11_refresh";
    private const string InvalidSessionType = "https://fecha11.app/errors/invalid-session";

    /// <summary>Quantas vezes o caso de corrida real é repetido — aumenta a chance de expor uma janela de corrida real sem ficar lento.</summary>
    private const int ConcurrentRounds = 5;

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    /// <summary>Registra e confirma o e-mail pelo mesmo fluxo de produção (job de envio → link → confirm-email).</summary>
    private static async Task<Guid> RegisterAndConfirmAsync(WebApplicationFactory<Program> factory, HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync(RegisterPath, new
        {
            fullName = "Sessao Teste",
            email,
            password = ValidPassword,
            passwordConfirmation = ValidPassword,
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
        var userId = Guid.Parse(body!.RootElement.GetProperty("id").GetString()!);

        await RunSendVerificationJobAsync(factory, userId);
        var (_, token) = ParseLink(GetLastLink(factory, email));

        var confirm = await client.PostAsJsonAsync(ConfirmPath, new { userId, token });
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);

        return userId;
    }

    /// <summary>Faz login e devolve o valor em texto puro do refresh token (lido do <c>Set-Cookie</c>).</summary>
    private static async Task<string> LoginAndGetRefreshCookieAsync(HttpClient client, string email)
    {
        var response = await client.PostAsJsonAsync(LoginPath, new { email, password = ValidPassword });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var cookie = ExtractRefreshCookie(response);
        Assert.False(string.IsNullOrEmpty(cookie));

        return cookie!;
    }

    /// <summary>
    /// Valor do cookie <c>fecha11_refresh</c> no <c>Set-Cookie</c> da resposta.
    /// <c>null</c> se não há cookie desse nome; string vazia se o cookie foi
    /// apagado (<c>Response.Cookies.Delete</c>).
    /// </summary>
    private static string? ExtractRefreshCookie(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            return null;
        }

        var cookie = cookies.FirstOrDefault(c => c.StartsWith(RefreshCookieName + "=", StringComparison.Ordinal));
        if (cookie is null)
        {
            return null;
        }

        var valueEnd = cookie.IndexOf(';');
        return cookie[(RefreshCookieName.Length + 1)..(valueEnd < 0 ? cookie.Length : valueEnd)];
    }

    /// <summary>
    /// <c>WebApplicationFactory</c> liga <c>HandleCookies</c> por padrão: o
    /// cliente guardaria os <c>Set-Cookie</c> e os reenviaria sozinho, somando
    /// ao cookie que o teste põe manualmente no header <c>Cookie</c> (duas
    /// ocorrências do mesmo nome). Desligado aqui para que só o cookie que o
    /// teste escolhe chegue ao servidor.
    /// </summary>
    private static HttpClient CreateClientWithManualCookies(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    private static HttpRequestMessage BuildPost(string path, string? refreshCookieValue)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (refreshCookieValue is not null)
        {
            request.Headers.Add("Cookie", $"{RefreshCookieName}={refreshCookieValue}");
        }

        return request;
    }

    private static async Task<string> ReadAccessTokenAsync(HttpResponseMessage response)
    {
        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
        return body!.RootElement.GetProperty("accessToken").GetString()!;
    }

    private static async Task AssertInvalidSessionProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(InvalidSessionType, doc.RootElement.GetProperty("type").GetString());
    }

    private static async Task<RefreshToken> ReadRowAsync(WebApplicationFactory<Program> factory, string plainText)
    {
        var hash = RefreshTokenHasher.Hash(plainText);

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        return await db.Set<RefreshToken>().AsNoTracking().SingleAsync(refreshToken => refreshToken.TokenHash == hash);
    }

    private static async Task<List<RefreshToken>> ReadFamilyAsync(WebApplicationFactory<Program> factory, Guid familyId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        return await db.Set<RefreshToken>()
            .AsNoTracking()
            .Where(refreshToken => refreshToken.FamilyId == familyId)
            .ToListAsync();
    }

    /// <summary>Insere uma linha de refresh token diretamente no banco, com um texto puro conhecido pelo teste.</summary>
    private static async Task InsertRefreshRowAsync(
        WebApplicationFactory<Program> factory,
        Guid userId,
        Guid familyId,
        string plainText,
        DateTimeOffset? revokedAt)
    {
        var now = DateTimeOffset.UtcNow;

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        db.Set<RefreshToken>().Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            FamilyId = familyId,
            TokenHash = RefreshTokenHasher.Hash(plainText),
            CreatedAt = now,
            ExpiresAt = now.AddDays(30),
            RevokedAt = revokedAt,
        });

        await db.SaveChangesAsync();
    }

    private static async Task SetEmailConfirmedAsync(WebApplicationFactory<Program> factory, string email, bool value)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        var user = await db.Users.SingleAsync(u => u.NormalizedUserName == email.ToUpperInvariant());
        user.EmailConfirmed = value;

        await db.SaveChangesAsync();
    }

    private static string UnknownCookieValue() => $"inexistente-{Guid.NewGuid():N}";

    // ---------------------------------------------------------------------
    // Caso 1 — R4: renovação sequencial válida rotaciona o token.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Valid_refresh_returns_new_session_and_rotates_the_refresh_token()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("refresh");

        try
        {
            var userId = await RegisterAndConfirmAsync(factory, client, email);
            var loginCookie = await LoginAndGetRefreshCookieAsync(client, email);
            var original = await ReadRowAsync(factory, loginCookie);

            var response = await client.SendAsync(BuildPost(RefreshPath, loginCookie));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
            var root = body!.RootElement;

            Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("accessToken").GetString()));
            Assert.True(root.GetProperty("accessTokenExpiresAt").GetDateTimeOffset() > DateTimeOffset.UtcNow);
            Assert.Equal(userId.ToString(), root.GetProperty("user").GetProperty("id").GetString(), ignoreCase: true);
            Assert.Equal(email, root.GetProperty("user").GetProperty("email").GetString(), ignoreCase: true);

            // Refresh token só no cookie, nunca no corpo.
            Assert.False(root.TryGetProperty("refreshToken", out _));

            var newCookie = ExtractRefreshCookie(response);
            Assert.False(string.IsNullOrEmpty(newCookie));
            Assert.NotEqual(loginCookie, newCookie);

            // Linha original: revogada e apontando para o substituto.
            var revoked = await ReadRowAsync(factory, loginCookie);
            Assert.NotNull(revoked.RevokedAt);
            Assert.Equal(RefreshTokenHasher.Hash(newCookie!), revoked.ReplacedByTokenHash);

            // Linha nova: mesma família, ativa, validade absoluta herdada (ADR 0009).
            var fresh = await ReadRowAsync(factory, newCookie!);
            Assert.Equal(original.FamilyId, fresh.FamilyId);
            Assert.Null(fresh.RevokedAt);
            Assert.Equal(original.ExpiresAt, fresh.ExpiresAt);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 2 — reuso do token antigo logo depois da rotação (dentro da janela
    // de graça de 30s): devolve a MESMA resposta, sem gerar um terceiro token.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Reusing_the_rotated_token_inside_the_grace_window_returns_the_same_response()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("refreshreuse");

        try
        {
            await RegisterAndConfirmAsync(factory, client, email);
            var loginCookie = await LoginAndGetRefreshCookieAsync(client, email);
            var familyId = (await ReadRowAsync(factory, loginCookie)).FamilyId;

            var first = await client.SendAsync(BuildPost(RefreshPath, loginCookie));
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            var firstAccessToken = await ReadAccessTokenAsync(first);
            var firstCookie = ExtractRefreshCookie(first);

            // Segunda apresentação do MESMO token antigo, já revogado, dentro da janela de graça.
            var second = await client.SendAsync(BuildPost(RefreshPath, loginCookie));

            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            Assert.Equal(firstAccessToken, await ReadAccessTokenAsync(second));
            Assert.Equal(firstCookie, ExtractRefreshCookie(second));

            // Nenhuma terceira rotação: a família continua com exatamente uma linha ativa.
            var family = await ReadFamilyAsync(factory, familyId);
            Assert.Equal(2, family.Count);
            Assert.Equal(1, family.Count(refreshToken => refreshToken.RevokedAt is null));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 3 — ADR 0009, item 5: duas chamadas de refresh verdadeiramente
    // concorrentes com o MESMO cookie convergem para a mesma resposta e não
    // duplicam a rotação (uma única linha nova ativa na família).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Two_truly_concurrent_refreshes_with_the_same_cookie_converge_to_one_rotation()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("refreshrace");

        try
        {
            await RegisterAndConfirmAsync(factory, client, email);

            for (var round = 1; round <= ConcurrentRounds; round++)
            {
                var cookie = await LoginAndGetRefreshCookieAsync(client, email);
                var familyId = (await ReadRowAsync(factory, cookie)).FamilyId;

                // As duas requisições estão em voo ao mesmo tempo (Task.WhenAll sobre SendAsync).
                var responses = await Task.WhenAll(
                    client.SendAsync(BuildPost(RefreshPath, cookie)),
                    client.SendAsync(BuildPost(RefreshPath, cookie)));

                var first = responses[0];
                var second = responses[1];

                Assert.True(
                    first.StatusCode == HttpStatusCode.OK && second.StatusCode == HttpStatusCode.OK,
                    $"rodada {round}: esperado 200/200, veio {(int)first.StatusCode}/{(int)second.StatusCode}");

                var firstAccessToken = await ReadAccessTokenAsync(first);
                var secondAccessToken = await ReadAccessTokenAsync(second);
                Assert.True(
                    firstAccessToken == secondAccessToken,
                    $"rodada {round}: as duas respostas deveriam trazer o mesmo accessToken (convergência do cache).");

                var firstCookie = ExtractRefreshCookie(first);
                var secondCookie = ExtractRefreshCookie(second);
                Assert.True(!string.IsNullOrEmpty(firstCookie), $"rodada {round}: primeira resposta sem cookie novo.");
                Assert.True(
                    firstCookie == secondCookie,
                    $"rodada {round}: as duas respostas deveriam trazer o mesmo Set-Cookie (sem cookie órfão).");
                Assert.NotEqual(cookie, firstCookie);

                // Banco: login original (revogado) + exatamente UMA linha nova ativa — nada de duas filhas.
                var family = await ReadFamilyAsync(factory, familyId);
                Assert.True(family.Count == 2, $"rodada {round}: família deveria ter 2 linhas, tem {family.Count}.");
                Assert.True(
                    family.Count(refreshToken => refreshToken.RevokedAt is null) == 1,
                    $"rodada {round}: deveria existir exatamente 1 linha ativa na família.");
            }
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 4 — reuso de token já revogado FORA da janela de graça: revoga a
    // família inteira (incluindo a linha ativa), 401 genérico. Estado montado
    // direto no banco, sem esperar 30s reais.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Reusing_a_revoked_token_outside_the_grace_window_revokes_the_whole_family()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("refreshsteal");

        try
        {
            await RegisterAndConfirmAsync(factory, client, email);
            var activeCookie = await LoginAndGetRefreshCookieAsync(client, email);
            var active = await ReadRowAsync(factory, activeCookie);

            // Token antigo, já revogado há um tempo — sem entrada no cache de graça.
            var staleCookie = $"antigo-{Guid.NewGuid():N}";
            await InsertRefreshRowAsync(
                factory,
                active.UserId,
                active.FamilyId,
                staleCookie,
                revokedAt: DateTimeOffset.UtcNow.AddMinutes(-5));

            var response = await client.SendAsync(BuildPost(RefreshPath, staleCookie));

            await AssertInvalidSessionProblemAsync(response);
            Assert.True(string.IsNullOrEmpty(ExtractRefreshCookie(response)), "Não deveria haver Set-Cookie com valor de sessão.");

            // Família inteira revogada, inclusive a linha ativa do login.
            var family = await ReadFamilyAsync(factory, active.FamilyId);
            Assert.True(family.All(refreshToken => refreshToken.RevokedAt is not null));

            // E o token ativo que sobrou não funciona mais.
            var afterwards = await client.SendAsync(BuildPost(RefreshPath, activeCookie));
            await AssertInvalidSessionProblemAsync(afterwards);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 5 — /refresh sem cookie algum → 401 invalid-session, sem cookie novo.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Refresh_without_cookie_returns_401_invalid_session_and_no_new_cookie()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);

        var response = await client.SendAsync(BuildPost(RefreshPath, refreshCookieValue: null));

        await AssertInvalidSessionProblemAsync(response);

        // Só um cookie apagado (vazio) é aceitável — nunca um cookie de sessão com valor.
        var cookie = ExtractRefreshCookie(response);
        Assert.True(string.IsNullOrEmpty(cookie), "Não deveria haver Set-Cookie com valor de sessão.");
    }

    // ---------------------------------------------------------------------
    // Caso 6 — /refresh com valor de cookie que não corresponde a nenhum hash → 401.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Refresh_with_unknown_cookie_value_returns_401_invalid_session()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);

        var response = await client.SendAsync(BuildPost(RefreshPath, UnknownCookieValue()));

        await AssertInvalidSessionProblemAsync(response);

        var cookie = ExtractRefreshCookie(response);
        Assert.True(string.IsNullOrEmpty(cookie), "Não deveria haver Set-Cookie com valor de sessão.");
    }

    // ---------------------------------------------------------------------
    // Caso 7 — conta deixou de estar confirmada entre o login e o refresh →
    // 401 (defesa em profundidade) e o token NÃO é revogado (plano: este
    // caminho não revoga nada).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Refresh_refuses_when_account_is_no_longer_confirmed_and_does_not_revoke_the_token()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("refreshunconf");

        try
        {
            await RegisterAndConfirmAsync(factory, client, email);
            var cookie = await LoginAndGetRefreshCookieAsync(client, email);

            await SetEmailConfirmedAsync(factory, email, value: false);

            var response = await client.SendAsync(BuildPost(RefreshPath, cookie));

            await AssertInvalidSessionProblemAsync(response);

            var row = await ReadRowAsync(factory, cookie);
            Assert.Null(row.RevokedAt);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 8 — R5: logout é sempre 200 e revoga só a linha apresentada.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Logout_is_always_200_and_revokes_only_the_presented_token()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("logout");

        try
        {
            await RegisterAndConfirmAsync(factory, client, email);
            var cookie = await LoginAndGetRefreshCookieAsync(client, email);
            var active = await ReadRowAsync(factory, cookie);

            // Segunda linha ativa na MESMA família — não deve ser afetada pelo logout de `cookie`.
            var siblingCookie = $"irma-{Guid.NewGuid():N}";
            await InsertRefreshRowAsync(factory, active.UserId, active.FamilyId, siblingCookie, revokedAt: null);

            var withCookie = await client.SendAsync(BuildPost(LogoutPath, cookie));
            Assert.Equal(HttpStatusCode.OK, withCookie.StatusCode);
            Assert.Contains(RefreshCookieName + "=", string.Join(";", withCookie.Headers.GetValues("Set-Cookie")));

            var revoked = await ReadRowAsync(factory, cookie);
            Assert.NotNull(revoked.RevokedAt);

            var sibling = await ReadRowAsync(factory, siblingCookie);
            Assert.Null(sibling.RevokedAt);

            // Sem cookie nenhum → ainda 200 (idempotente).
            var withoutCookie = await client.SendAsync(BuildPost(LogoutPath, refreshCookieValue: null));
            Assert.Equal(HttpStatusCode.OK, withoutCookie.StatusCode);

            // Cookie inexistente → ainda 200 (idempotente).
            var withUnknown = await client.SendAsync(BuildPost(LogoutPath, UnknownCookieValue()));
            Assert.Equal(HttpStatusCode.OK, withUnknown.StatusCode);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 9 — depois do logout, o token revogado não renova mais a sessão.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task After_logout_the_revoked_token_no_longer_refreshes_the_session()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("afterlogout");

        try
        {
            await RegisterAndConfirmAsync(factory, client, email);
            var cookie = await LoginAndGetRefreshCookieAsync(client, email);

            var logout = await client.SendAsync(BuildPost(LogoutPath, cookie));
            Assert.Equal(HttpStatusCode.OK, logout.StatusCode);

            var refresh = await client.SendAsync(BuildPost(RefreshPath, cookie));

            await AssertInvalidSessionProblemAsync(refresh);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 10 — conta bloqueada (lockout) entre o login e o refresh → 401
    // invalid-session (mesmo caminho de defesa em profundidade do caso 7,
    // condição `IsLockedOutAsync` em RefreshSessionUseCase) e o token NÃO é
    // revogado. Lockout montado direto no banco (LockoutEnd no futuro).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Refresh_refuses_when_account_is_locked_out_and_does_not_revoke_the_token()
    {
        await using var factory = new VerificationTestFactory("Development", resendApiKey: null);
        using var client = CreateClientWithManualCookies(factory);
        var email = UniqueEmail("refreshlocked");

        try
        {
            await RegisterAndConfirmAsync(factory, client, email);
            var cookie = await LoginAndGetRefreshCookieAsync(client, email);

            await SetLockoutEndAsync(factory, email, DateTimeOffset.UtcNow.AddMinutes(15));

            var response = await client.SendAsync(BuildPost(RefreshPath, cookie));

            await AssertInvalidSessionProblemAsync(response);

            var row = await ReadRowAsync(factory, cookie);
            Assert.Null(row.RevokedAt);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    private static async Task SetLockoutEndAsync(WebApplicationFactory<Program> factory, string email, DateTimeOffset lockoutEnd)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        var user = await db.Users.SingleAsync(u => u.NormalizedUserName == email.ToUpperInvariant());
        user.LockoutEnd = lockoutEnd;

        await db.SaveChangesAsync();
    }
}
