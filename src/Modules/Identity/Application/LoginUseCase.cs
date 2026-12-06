using System.Security.Cryptography;
using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Identity.Application;

/// <summary>Resultado possível de <see cref="LoginUseCase"/>.</summary>
public enum LoginOutcome
{
    InvalidCredentials,
    EmailNotVerified,
    Success,
}

/// <summary>
/// Resultado de <see cref="LoginUseCase.ExecuteAsync"/> — carrega só os dados
/// relevantes para o <c>Outcome</c> (controller traduz em
/// <c>IActionResult</c>/Problem Details + <c>Set-Cookie</c>, nunca decide
/// regra de negócio).
/// </summary>
public sealed class LoginResult
{
    private LoginResult(
        LoginOutcome outcome,
        string? accessToken,
        DateTimeOffset? accessTokenExpiresAt,
        string? refreshToken,
        DateTimeOffset? refreshTokenExpiresAt,
        Guid userId,
        string? email)
    {
        Outcome = outcome;
        AccessToken = accessToken;
        AccessTokenExpiresAt = accessTokenExpiresAt;
        RefreshToken = refreshToken;
        RefreshTokenExpiresAt = refreshTokenExpiresAt;
        UserId = userId;
        Email = email;
    }

    public LoginOutcome Outcome { get; }

    public string? AccessToken { get; }

    public DateTimeOffset? AccessTokenExpiresAt { get; }

    /// <summary>Refresh token em texto puro — só existe em memória até o controller gravar o cookie; nunca logado.</summary>
    public string? RefreshToken { get; }

    /// <summary>
    /// Validade absoluta por família (ADR 0009) do refresh token recém-criado
    /// — o controller usa este valor, nunca recalcula +30 dias a partir de
    /// "agora", ao gravar o cookie (mesmo princípio vale na rotação, Fatia 2).
    /// </summary>
    public DateTimeOffset? RefreshTokenExpiresAt { get; }

    public Guid UserId { get; }

    public string? Email { get; }

    public static LoginResult InvalidCredentials() =>
        new(LoginOutcome.InvalidCredentials, null, null, null, null, default, null);

    public static LoginResult EmailNotVerified() =>
        new(LoginOutcome.EmailNotVerified, null, null, null, null, default, null);

    public static LoginResult Success(
        string accessToken,
        DateTimeOffset accessTokenExpiresAt,
        string refreshToken,
        DateTimeOffset refreshTokenExpiresAt,
        Guid userId,
        string email) =>
        new(LoginOutcome.Success, accessToken, accessTokenExpiresAt, refreshToken, refreshTokenExpiresAt, userId, email);
}

/// <summary>
/// Caso de uso de login (R1, R2, R3, R8 parcial — `.specs/0003-login-session-protected-routes.md`).
/// Sequência exata exigida pelo plano (`.plans/0003-...-plan.md`, "Login:
/// ordem de checagem e lockout") — nunca reordenar sem atualizar
/// plano/ADR 0009:
/// 1) localizar por e-mail; 2) não encontrado → hash fixo + 401 genérico;
/// 3) encontrado + bloqueado → 401 genérico; 4) senha errada → AccessFailedAsync
/// + 401 genérico; 5) senha certa → ResetAccessFailedCountAsync; 6) e-mail não
/// confirmado → 403 email-not-verified; 7) emite tokens, persiste a primeira
/// linha da família de refresh token, 200.
/// </summary>
public sealed class LoginUseCase(
    UserManager<ApplicationUser> userManager,
    IPasswordHasher<ApplicationUser> passwordHasher,
    JwtTokenGenerator jwtTokenGenerator,
    DbContext dbContext)
{
    /// <summary>
    /// Hash fixo pré-computado (mesmo <c>PasswordHasher&lt;TUser&gt;</c>
    /// default do projeto, gerado uma única vez para uma senha fictícia que
    /// nunca corresponde a uma conta real) — usado só para gastar um tempo de
    /// CPU parecido com o caminho de usuário real quando o e-mail não existe,
    /// mitigando um oráculo de tempo que revele existência de conta (ADR 0009
    /// / plano, "Login: ordem de checagem e lockout", item 2). O resultado da
    /// verificação é sempre ignorado.
    /// </summary>
    private const string DummyPasswordHash =
        "AQAAAAIAAYagAAAAEFOBQmhH6ol31MOQ00suntnUPyGxCmj+LNNopWNlpvBvZJ0NofI2LpnS4hCbAWTSCw==";

    private static readonly ApplicationUser DummyUser = new();

    public async Task<LoginResult> ExecuteAsync(string email, string password, CancellationToken cancellationToken)
    {
        // Mesmo padrão de normalização de e-mail já estabelecido em
        // RegisterUserUseCase/ResendVerificationUseCase: UserManager normaliza
        // internamente, não reinventa aqui.
        var user = await userManager.FindByEmailAsync(email);

        if (user is null)
        {
            _ = passwordHasher.VerifyHashedPassword(DummyUser, DummyPasswordHash, password);
            return LoginResult.InvalidCredentials();
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            // Mesmo hash fictício do ramo "usuário não encontrado" (item 2 do
            // plano) — sem isto, o tempo de resposta deste ramo (rápido,
            // retorna na hora) seria mensuravelmente diferente do ramo acima,
            // reabrindo o mesmo oráculo de tempo que a mitigação já tenta
            // fechar (achado do Advisor, revisão final). Nunca revela que a
            // conta existe e está bloqueada — mesmo outcome de credenciais
            // inválidas.
            _ = passwordHasher.VerifyHashedPassword(DummyUser, DummyPasswordHash, password);
            return LoginResult.InvalidCredentials();
        }

        if (!await userManager.CheckPasswordAsync(user, password))
        {
            await userManager.AccessFailedAsync(user);
            return LoginResult.InvalidCredentials();
        }

        await userManager.ResetAccessFailedCountAsync(user);

        if (!user.EmailConfirmed)
        {
            return LoginResult.EmailNotVerified();
        }

        var accessToken = jwtTokenGenerator.Generate(user);
        var (refreshTokenPlainText, refreshTokenHash) = GenerateRefreshToken();

        var now = DateTimeOffset.UtcNow;
        var refreshTokenId = Guid.NewGuid();
        var refreshTokenExpiresAt = now.AddDays(30);

        // Início de uma família nova (ADR 0009): o primeiro token de uma
        // família usa FamilyId == Id. Rotação (Fatia 2) propaga o mesmo
        // FamilyId e herda este ExpiresAt (absoluto, nunca estendido).
        dbContext.Add(new RefreshToken
        {
            Id = refreshTokenId,
            UserId = user.Id,
            FamilyId = refreshTokenId,
            TokenHash = refreshTokenHash,
            CreatedAt = now,
            ExpiresAt = refreshTokenExpiresAt,
        });

        await dbContext.SaveChangesAsync(cancellationToken);

        return LoginResult.Success(
            accessToken.Token,
            accessToken.ExpiresAt,
            refreshTokenPlainText,
            refreshTokenExpiresAt,
            user.Id,
            user.Email!);
    }

    private static (string PlainText, string Hash) GenerateRefreshToken()
    {
        var plainText = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        return (plainText, RefreshTokenHasher.Hash(plainText));
    }
}
