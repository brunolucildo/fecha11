using System.ComponentModel.DataAnnotations;
using Fecha11.Modules.Identity.Application;
using Fecha11.Modules.Identity.Infrastructure;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Hosting;

namespace Fecha11.Modules.Identity.Presentation.Controllers;

/// <summary>
/// Endpoints de autenticação (módulo Identity). Cobre o cadastro (R1, R2, R3,
/// R8 — spec 0002), a verificação de e-mail (R4, R5, R6, R9 — spec 0002) e,
/// da spec 0003/ADR 0009: login + <c>/me</c> protegido (R1, R2, R3, R7) e
/// renovação/logout (R4, R5).
///
/// Controller fino (`.docs/DEVELOPMENT.md`/`.docs/ARCHITECTURE.md`): só
/// valida o request (model binding), chama o caso de uso de
/// <c>Application/</c> e traduz o resultado em <c>IActionResult</c>/Problem
/// Details (+ <c>Set-Cookie</c> do refresh token, no login) — nenhuma
/// orquestração mora aqui.
/// </summary>
[ApiController]
[Route("api/v1/auth")]
[EnableRateLimiting(RateLimiterPolicyNames.AuthEndpoints)]
public sealed class AuthController(
    RegisterUserUseCase registerUserUseCase,
    ConfirmEmailUseCase confirmEmailUseCase,
    ResendVerificationUseCase resendVerificationUseCase,
    LoginUseCase loginUseCase,
    GetCurrentUserUseCase getCurrentUserUseCase,
    RefreshSessionUseCase refreshSessionUseCase,
    LogoutUseCase logoutUseCase,
    RequestPasswordResetUseCase requestPasswordResetUseCase,
    ResetPasswordUseCase resetPasswordUseCase,
    ChangePasswordUseCase changePasswordUseCase,
    IWebHostEnvironment environment) : ControllerBase
{
    /// <summary>
    /// Nome do cookie do refresh token (ADR 0009). <c>httpOnly</c>,
    /// <c>SameSite=Lax</c> em todos os ambientes (o rewrite do front elimina
    /// o cross-site — ver ADR 0009), <c>Secure</c> fora de Development.
    /// </summary>
    private const string RefreshTokenCookieName = "fecha11_refresh";

    /// <summary>Cadastro (R1, R2, R3) — orquestração em <see cref="RegisterUserUseCase"/>.</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(RegisterResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        // Validado manualmente (não só no front) antes de qualquer chamada ao
        // Identity (R3 do plano, seção "Decisões e premissas").
        if (!string.Equals(request.Password, request.PasswordConfirmation, StringComparison.Ordinal))
        {
            ModelState.AddModelError(
                nameof(request.PasswordConfirmation),
                "A confirmação de senha não corresponde à senha informada.");
            return ValidationProblem(ModelState);
        }

        var result = await registerUserUseCase.ExecuteAsync(
            request.FullName,
            request.Email,
            request.Password,
            cancellationToken);

        switch (result.Outcome)
        {
            case RegisterUserOutcome.Created:
                return StatusCode(StatusCodes.Status201Created, new RegisterResponse(result.UserId, result.Email!));

            case RegisterUserOutcome.EmailAlreadyRegistered:
                // R2: nunca diferenciar qual dado colidiu (e-mail ou username) —
                // sempre o mesmo 409 genérico.
                return Problem(
                    type: "https://fecha11.app/errors/email-already-registered",
                    title: "E-mail já cadastrado",
                    detail: "Não foi possível concluir o cadastro com os dados informados.",
                    statusCode: StatusCodes.Status409Conflict);

            default:
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(error.Code, error.Description);
                }

                return ValidationProblem(ModelState);
        }
    }

    /// <summary>Confirmação de e-mail (R5, R9) — orquestração em <see cref="ConfirmEmailUseCase"/>.</summary>
    [HttpPost("confirm-email")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ConfirmEmailResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ConfirmEmail(ConfirmEmailRequest request)
    {
        var outcome = await confirmEmailUseCase.ExecuteAsync(request.UserId, request.Token);

        return outcome switch
        {
            // R9: clique duplicado é idempotente, não é erro.
            ConfirmEmailOutcome.AlreadyVerified => Ok(new ConfirmEmailResponse(AlreadyVerified: true)),
            ConfirmEmailOutcome.Confirmed => Ok(new ConfirmEmailResponse(AlreadyVerified: false)),
            _ => InvalidOrExpiredLinkProblem(),
        };
    }

    /// <summary>Reenvio do e-mail de verificação (R6) — orquestração em <see cref="ResendVerificationUseCase"/>.</summary>
    [HttpPost("resend-verification")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ResendVerification(ResendVerificationRequest request)
    {
        // Sempre responde 202, independente de a conta existir, já estar
        // verificada, ou o e-mail ser inválido (R2 — nenhuma branch pode
        // vazar informação diferente).
        await resendVerificationUseCase.ExecuteAsync(request.Email);

        return Accepted();
    }

    /// <summary>Login (R1, R2, R3 — spec 0003) — orquestração em <see cref="LoginUseCase"/>.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var result = await loginUseCase.ExecuteAsync(request.Email, request.Password, cancellationToken);

        switch (result.Outcome)
        {
            case LoginOutcome.Success:
                AppendRefreshTokenCookie(result.RefreshToken!, result.RefreshTokenExpiresAt!.Value);

                return Ok(new LoginResponse(
                    result.AccessToken!,
                    result.AccessTokenExpiresAt!.Value,
                    new UserSummary(result.UserId, result.Email!)));

            case LoginOutcome.EmailNotVerified:
                // R2 da spec 0003: só alcançável depois de a senha já ter
                // sido validada — mesmo type/title/detail reaproveitados do
                // gate de acesso da spec 0002 (ProblemDetailsAuthorizationMiddlewareResultHandler).
                return EmailNotVerifiedProblem();

            default:
                // R3: credenciais erradas, conta inexistente e conta
                // bloqueada por lockout usam o mesmo 401 genérico — nenhuma
                // das três é diferenciável externamente.
                return InvalidCredentialsProblem();
        }
    }

    /// <summary>
    /// <c>/me</c> (R7 — primeiro endpoint de negócio protegido de verdade do
    /// projeto, ADR 0009). Esquema de autenticação é o default (JWT, ver
    /// <c>Program.cs</c>); a policy <c>EmailVerified</c> é defesa em
    /// profundidade (reaproveitada sem alteração — spec 0002). Rate limit
    /// mais generoso que os demais endpoints de auth (R8 não se aplica aqui:
    /// não é um endpoint sensível a força bruta).
    /// </summary>
    [HttpGet("me")]
    [Authorize(Policy = Policies.EmailVerified)]
    [EnableRateLimiting(RateLimiterPolicyNames.SessionMaintenance)]
    [ProducesResponseType(typeof(UserSummary), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Me()
    {
        var currentUser = await getCurrentUserUseCase.ExecuteAsync(User);

        // Não deveria acontecer (o [Authorize] já exige um ClaimsPrincipal
        // autenticado e com EmailConfirmed == true) — defesa em profundidade,
        // não um caminho esperado.
        return currentUser is null
            ? InvalidCredentialsProblem()
            : Ok(new UserSummary(currentUser.Id, currentUser.Email));
    }

    /// <summary>
    /// Renovação de sessão (R4 — spec 0003, ADR 0009) — orquestração em
    /// <see cref="RefreshSessionUseCase"/>. Sem corpo de request: lê o cookie
    /// do refresh token. Mesma policy de rate limit generosa de <c>/me</c>
    /// (<see cref="RateLimiterPolicyNames.SessionMaintenance"/>) — chamado a
    /// cada renovação silenciosa do front, não é um endpoint sensível a
    /// força bruta como <c>/login</c>.
    /// </summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimiterPolicyNames.SessionMaintenance)]
    [ProducesResponseType(typeof(LoginResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        var presentedToken = Request.Cookies[RefreshTokenCookieName];

        if (string.IsNullOrEmpty(presentedToken))
        {
            Response.Cookies.Delete(RefreshTokenCookieName);
            return InvalidSessionProblem();
        }

        var result = await refreshSessionUseCase.ExecuteAsync(presentedToken, cancellationToken);

        if (result.Outcome != RefreshSessionOutcome.Success)
        {
            Response.Cookies.Delete(RefreshTokenCookieName);
            return InvalidSessionProblem();
        }

        var rotation = result.Rotation!;
        AppendRefreshTokenCookie(rotation.RefreshToken, rotation.RefreshTokenExpiresAt);

        return Ok(new LoginResponse(
            rotation.AccessToken,
            rotation.AccessTokenExpiresAt,
            new UserSummary(rotation.UserId, rotation.Email)));
    }

    /// <summary>
    /// Logout (R5 — spec 0003) — orquestração em <see cref="LogoutUseCase"/>.
    /// Sempre <c>200</c>, sempre limpa o cookie, independente do resultado
    /// interno (idempotente, mesmo princípio de R9 da spec 0002).
    /// </summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimiterPolicyNames.SessionMaintenance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        var presentedToken = Request.Cookies[RefreshTokenCookieName];

        await logoutUseCase.ExecuteAsync(presentedToken, cancellationToken);

        Response.Cookies.Delete(RefreshTokenCookieName);

        return Ok();
    }

    /// <summary>
    /// Esqueci minha senha (R1, R2 — spec 0004) — orquestração em
    /// <see cref="RequestPasswordResetUseCase"/>. Fica na policy de classe
    /// (<see cref="RateLimiterPolicyNames.AuthEndpoints"/>, sem override —
    /// mesma categoria de risco de força bruta de <c>login</c>/<c>register</c>,
    /// não manutenção de sessão como <c>me</c>/<c>refresh</c>/<c>logout</c>).
    /// </summary>
    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        // Sempre responde 202, independente de a conta existir, de
        // EmailConfirmed, ou de o e-mail ser inválido (R2 — nenhuma branch
        // pode vazar informação diferente, inclusive quanto ao tempo de
        // resposta — garantido dentro do caso de uso, não aqui).
        await requestPasswordResetUseCase.ExecuteAsync(request.Email, cancellationToken);

        return Accepted();
    }

    /// <summary>
    /// Redefinir senha a partir do link de "esqueci minha senha" (R3, R4, R7
    /// — spec 0004) — orquestração em <see cref="ResetPasswordUseCase"/>.
    /// Fica na policy de classe (<see cref="RateLimiterPolicyNames.AuthEndpoints"/>,
    /// sem override — mesma categoria de risco de <c>forgot-password</c>).
    /// </summary>
    [HttpPost("reset-password")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        // Validado manualmente (não só no front) antes de qualquer chamada ao
        // Identity — mesmo padrão de Register (plano, "Decisões e premissas",
        // "Front-end").
        if (!string.Equals(request.NewPassword, request.NewPasswordConfirmation, StringComparison.Ordinal))
        {
            ModelState.AddModelError(
                nameof(request.NewPasswordConfirmation),
                "A confirmação de senha não corresponde à senha informada.");
            return ValidationProblem(ModelState);
        }

        var result = await resetPasswordUseCase.ExecuteAsync(
            request.UserId,
            request.Token,
            request.NewPassword,
            cancellationToken);

        switch (result.Outcome)
        {
            case ResetPasswordOutcome.Success:
                return Ok();

            case ResetPasswordOutcome.PasswordPolicyFailed:
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(error.Code, error.Description);
                }

                return ValidationProblem(ModelState);

            default:
                return InvalidOrExpiredResetLinkProblem();
        }
    }

    /// <summary>
    /// Trocar senha autenticada (R5, R6, R7 caminho de troca — spec 0004) —
    /// orquestração em <see cref="ChangePasswordUseCase"/>. Mesma policy de
    /// autorização de <c>/me</c> (<see cref="Policies.EmailVerified"/>). Fica
    /// na policy de rate limit de classe (<see cref="RateLimiterPolicyNames.AuthEndpoints"/>,
    /// sem override — mesma categoria de risco de verificação/troca de
    /// credencial de <c>login</c>/<c>forgot-password</c>/<c>reset-password</c>,
    /// não manutenção de sessão como <c>me</c>/<c>refresh</c>/<c>logout</c>).
    /// Lê o cookie <c>fecha11_refresh</c> da mesma forma que <c>refresh</c>/
    /// <c>logout</c> já fazem — não o reescreve nem o limpa, a troca de senha
    /// não desloga a sessão atual.
    /// </summary>
    [HttpPost("change-password")]
    [Authorize(Policy = Policies.EmailVerified)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        // Validado manualmente (não só no front) antes de qualquer chamada ao
        // Identity — mesmo padrão de Register/ResetPassword.
        if (!string.Equals(request.NewPassword, request.NewPasswordConfirmation, StringComparison.Ordinal))
        {
            ModelState.AddModelError(
                nameof(request.NewPasswordConfirmation),
                "A confirmação de senha não corresponde à senha informada.");
            return ValidationProblem(ModelState);
        }

        var presentedRefreshToken = Request.Cookies[RefreshTokenCookieName];

        var result = await changePasswordUseCase.ExecuteAsync(
            User,
            request.CurrentPassword,
            request.NewPassword,
            presentedRefreshToken,
            cancellationToken);

        switch (result.Outcome)
        {
            case ChangePasswordOutcome.Success:
                return Ok();

            case ChangePasswordOutcome.PasswordPolicyFailed:
                foreach (var error in result.Errors)
                {
                    ModelState.AddModelError(error.Code, error.Description);
                }

                return ValidationProblem(ModelState);

            default:
                return IncorrectCurrentPasswordProblem();
        }
    }

    private void AppendRefreshTokenCookie(string refreshTokenPlainText, DateTimeOffset expiresAt) =>
        Response.Cookies.Append(RefreshTokenCookieName, refreshTokenPlainText, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = !environment.IsDevelopment(),
            // Recebido de quem gerou o token (login/rotação), nunca
            // recalculado aqui — validade absoluta por família (ADR 0009):
            // recalcular +30 dias a cada renovação estenderia a validade do
            // cookie além da validade real da família no banco.
            Expires = expiresAt,
        });

    private ObjectResult InvalidOrExpiredLinkProblem() => Problem(
        type: "https://fecha11.app/errors/invalid-or-expired-verification-link",
        title: "Link inválido ou expirado",
        detail: "O link de verificação é inválido ou expirou.",
        statusCode: StatusCodes.Status400BadRequest);

    /// <summary>
    /// 400 "invalid-or-expired-reset-link" (R4) — nunca diferencia token
    /// errado, expirado, já usado, ou um <c>userId</c> que não corresponde a
    /// ninguém (mesmo princípio de <see cref="InvalidOrExpiredLinkProblem"/>,
    /// para o link de redefinição de senha em vez do de verificação de
    /// e-mail).
    /// </summary>
    private ObjectResult InvalidOrExpiredResetLinkProblem() => Problem(
        type: "https://fecha11.app/errors/invalid-or-expired-reset-link",
        title: "Link inválido ou expirado",
        detail: "O link de redefinição de senha é inválido ou expirou.",
        statusCode: StatusCodes.Status400BadRequest);

    /// <summary>
    /// 400 "incorrect-current-password" (R6) — nunca diferencia senha atual
    /// errada de conta temporariamente bloqueada por lockout (mesmo princípio
    /// genérico de <see cref="InvalidCredentialsProblem"/> para o login).
    /// </summary>
    private ObjectResult IncorrectCurrentPasswordProblem() => Problem(
        type: "https://fecha11.app/errors/incorrect-current-password",
        title: "Senha atual incorreta",
        detail: "A senha atual informada não confere.",
        statusCode: StatusCodes.Status400BadRequest);

    /// <summary>401 genérico de login (R3) — nunca diferencia credenciais erradas, conta inexistente ou bloqueada.</summary>
    private ObjectResult InvalidCredentialsProblem() => Problem(
        type: "https://fecha11.app/errors/invalid-credentials",
        title: "E-mail ou senha incorretos",
        detail: "Não foi possível autenticar com as credenciais informadas.",
        statusCode: StatusCodes.Status401Unauthorized);

    /// <summary>
    /// 403 "email-not-verified" — mesmo <c>type</c>/<c>title</c>/<c>detail</c>
    /// já usados por <c>ProblemDetailsAuthorizationMiddlewareResultHandler</c>
    /// (spec 0002), reaproveitado aqui para o login (R2 da spec 0003) em vez
    /// de inventar um texto novo.
    /// </summary>
    private ObjectResult EmailNotVerifiedProblem() => Problem(
        type: "https://fecha11.app/errors/email-not-verified",
        title: "E-mail não verificado",
        detail: "Confirme seu e-mail para acessar este recurso.",
        statusCode: StatusCodes.Status403Forbidden);

    /// <summary>
    /// 401 genérico de <c>/refresh</c> (R4) — conceito diferente do 401 de
    /// <c>/login</c> (<see cref="InvalidCredentialsProblem"/>): aqui não há
    /// credencial nenhuma sendo verificada, só uma sessão (cookie ausente,
    /// token inexistente/expirado, ou reuso fora da janela de graça — ADR
    /// 0009). Nunca diferencia esses casos entre si.
    /// </summary>
    private ObjectResult InvalidSessionProblem() => Problem(
        type: "https://fecha11.app/errors/invalid-session",
        title: "Sessão inválida ou expirada",
        detail: "Faça login novamente para continuar.",
        statusCode: StatusCodes.Status401Unauthorized);
}

public sealed record RegisterRequest(
    [param: Required(ErrorMessage = "Nome completo é obrigatório.")]
    string FullName,
    [param: Required(ErrorMessage = "E-mail é obrigatório.")]
    [param: EmailAddress(ErrorMessage = "E-mail inválido.")]
    string Email,
    [param: Required(ErrorMessage = "Senha é obrigatória.")]
    string Password,
    [param: Required(ErrorMessage = "Confirmação de senha é obrigatória.")]
    string PasswordConfirmation);

/// <summary>Corpo de sucesso do cadastro — nunca expõe <c>EmailConfirmed</c> ou outro dado sensível (plano, "Contratos HTTP").</summary>
public sealed record RegisterResponse(Guid Id, string Email);

/// <summary>
/// Corpo de <c>confirm-email</c>. Sem anotações de validação: um
/// <c>userId</c>/<c>token</c> ausente ou malformado cai naturalmente no
/// caminho de "link inválido ou expirado" (usuário não encontrado, token não
/// decodifica, ou — <c>UserId</c>, que por isso é <c>string</c>, não
/// <c>Guid</c> — não faz parse), em vez de um 400 de validação com formato
/// diferente gerado pelo model binding automático do <c>[ApiController]</c>.
/// </summary>
public sealed record ConfirmEmailRequest(string? UserId, string? Token);

/// <summary>Corpo de sucesso de <c>confirm-email</c> (R5, R9).</summary>
public sealed record ConfirmEmailResponse(bool AlreadyVerified);

/// <summary>
/// Corpo de <c>resend-verification</c>. Sem anotações de validação (ex.
/// <c>[EmailAddress]</c>) de propósito: o endpoint sempre responde 202 mesmo
/// para um e-mail malformado (R2/R6) — uma validação automática do
/// <c>[ApiController]</c> geraria um 400 diferente e vazaria informação.
/// </summary>
public sealed record ResendVerificationRequest(string? Email);

/// <summary>
/// Corpo de <c>login</c>. Sem <c>[EmailAddress]</c> de propósito, mesmo
/// motivo de <see cref="ResendVerificationRequest"/>: um e-mail malformado
/// deve cair no mesmo 401 genérico de "credenciais inválidas" (via
/// <c>UserManager.FindByEmailAsync</c> não encontrando ninguém), não num 400
/// de validação automática que diferenciaria o motivo da recusa (R3).
/// </summary>
public sealed record LoginRequest(
    [param: Required(ErrorMessage = "E-mail é obrigatório.")]
    string Email,
    [param: Required(ErrorMessage = "Senha é obrigatória.")]
    string Password);

/// <summary>Resumo do usuário autenticado — só <c>{ id, email }</c> (ADR 0009, perfil completo é a spec 0005).</summary>
public sealed record UserSummary(Guid Id, string Email);

/// <summary>Corpo de sucesso do login — o refresh token vai só no cookie <c>Set-Cookie</c>, nunca no corpo.</summary>
public sealed record LoginResponse(string AccessToken, DateTimeOffset AccessTokenExpiresAt, UserSummary User);

/// <summary>
/// Corpo de <c>forgot-password</c>. Sem anotações de validação (ex.
/// <c>[EmailAddress]</c>) de propósito, mesmo motivo de
/// <see cref="ResendVerificationRequest"/> (plano da spec 0004, "Contratos
/// HTTP" — achado M6 do Advisor): o endpoint sempre responde 202 mesmo para
/// um e-mail malformado (R2) — uma validação automática do
/// <c>[ApiController]</c> geraria um 400 diferente e vazaria informação.
/// </summary>
public sealed record ForgotPasswordRequest(string? Email);

/// <summary>
/// Corpo de <c>reset-password</c>. <c>UserId</c> é <c>string?</c>, não
/// <c>Guid</c> (mesma convenção de <see cref="ConfirmEmailRequest.UserId"/>)
/// — o parse para <c>Guid</c> acontece no caso de uso, e um valor malformado
/// cai no mesmo branch de "não corresponde a ninguém"
/// (<c>invalid-or-expired-reset-link</c>), sem expor a diferença.
/// </summary>
public sealed record ResetPasswordRequest(
    string? UserId,
    string? Token,
    [param: Required(ErrorMessage = "Nova senha é obrigatória.")]
    string NewPassword,
    [param: Required(ErrorMessage = "Confirmação de senha é obrigatória.")]
    string NewPasswordConfirmation);

/// <summary>
/// Corpo de <c>change-password</c> (autenticado, <c>Authorization: Bearer</c>).
/// Checagem manual de confirmação de senha antes do caso de uso — mesmo
/// padrão de <see cref="RegisterRequest"/>/<see cref="ResetPasswordRequest"/>.
/// </summary>
public sealed record ChangePasswordRequest(
    [param: Required(ErrorMessage = "Senha atual é obrigatória.")]
    string CurrentPassword,
    [param: Required(ErrorMessage = "Nova senha é obrigatória.")]
    string NewPassword,
    [param: Required(ErrorMessage = "Confirmação de senha é obrigatória.")]
    string NewPasswordConfirmation);
