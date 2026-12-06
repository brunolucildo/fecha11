using System.ComponentModel.DataAnnotations;
using Fecha11.Modules.Identity.Application;
using Fecha11.Modules.Identity.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Fecha11.Modules.Identity.Presentation.Controllers;

/// <summary>
/// Endpoints de autenticação (módulo Identity). Esta fatia cobre o cadastro
/// (R1, R2, R3, R8) e a verificação de e-mail — envio assíncrono, confirmação
/// e reenvio (R4, R5, R6, R9). O gate de acesso para conta não verificada é
/// da fatia 3 (`.plans/0002-user-registration-email-verification-plan.md`).
///
/// Controller fino (`.docs/DEVELOPMENT.md`/`.docs/ARCHITECTURE.md`): só
/// valida o request (model binding), chama o caso de uso de
/// <c>Application/</c> e traduz o resultado em <c>IActionResult</c>/Problem
/// Details — nenhuma orquestração mora aqui.
/// </summary>
[ApiController]
[Route("api/v1/auth")]
[EnableRateLimiting(RateLimiterPolicyNames.AuthEndpoints)]
public sealed class AuthController(
    RegisterUserUseCase registerUserUseCase,
    ConfirmEmailUseCase confirmEmailUseCase,
    ResendVerificationUseCase resendVerificationUseCase) : ControllerBase
{
    /// <summary>Cadastro (R1, R2, R3) — orquestração em <see cref="RegisterUserUseCase"/>.</summary>
    [HttpPost("register")]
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
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ResendVerification(ResendVerificationRequest request)
    {
        // Sempre responde 202, independente de a conta existir, já estar
        // verificada, ou o e-mail ser inválido (R2 — nenhuma branch pode
        // vazar informação diferente).
        await resendVerificationUseCase.ExecuteAsync(request.Email);

        return Accepted();
    }

    private ObjectResult InvalidOrExpiredLinkProblem() => Problem(
        type: "https://fecha11.app/errors/invalid-or-expired-verification-link",
        title: "Link inválido ou expirado",
        detail: "O link de verificação é inválido ou expirou.",
        statusCode: StatusCodes.Status400BadRequest);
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
