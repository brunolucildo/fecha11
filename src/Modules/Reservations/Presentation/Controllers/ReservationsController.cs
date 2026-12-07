using System.Security.Claims;
using Fecha11.Modules.Reservations.Application;
using Fecha11.Shared.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Fecha11.Modules.Reservations.Presentation.Controllers;

/// <summary>
/// Solicitação de reserva (spec 0010, R1–R8) — orquestração em
/// <see cref="RequestReservationUseCase"/>. Controller fino: traduz o resultado
/// em <c>IActionResult</c>/Problem Details. <c>userId</c> sempre do claim do
/// JWT, nunca do corpo (a rota não recebe corpo). Sem rate limit dedicado
/// (decisão P3 do plano 0010): a unicidade e a idempotência já bloqueiam
/// repetição.
/// </summary>
[ApiController]
[Route("api/v1/matches/{id:guid}/occurrences/{occurrenceId:guid}/reservations")]
[Authorize(Policy = Policies.EmailVerified)]
public sealed class ReservationsController(RequestReservationUseCase requestReservationUseCase) : ControllerBase
{
    /// <summary>
    /// <c>201</c> com o status da reserva (<c>Confirmed</c> no modo
    /// automático, <c>Pending</c> no manual). <c>404</c> para ids inexistentes
    /// ou que não se pertencem; <c>409</c> para conflitos de estado;
    /// <c>422</c> para idade/data de nascimento.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(ReservationResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> RequestReservation(Guid id, Guid occurrenceId, CancellationToken cancellationToken)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var result = await requestReservationUseCase.ExecuteAsync(
            new RequestReservationInput(id, occurrenceId, userId),
            cancellationToken);

        return result.Outcome switch
        {
            RequestReservationOutcome.Created => StatusCode(
                StatusCodes.Status201Created,
                new ReservationResponse(result.Reservation!.Id, result.Reservation.Status.ToString())),
            RequestReservationOutcome.OccurrenceClosed => OccurrenceClosedProblem(),
            RequestReservationOutcome.AlreadyReserved => AlreadyReservedProblem(),
            RequestReservationOutcome.OccurrenceFull => OccurrenceFullProblem(),
            RequestReservationOutcome.AgeNotAllowed => AgeNotAllowedProblem(),
            RequestReservationOutcome.BirthDateRequired => BirthDateRequiredProblem(),
            _ => MatchNotFoundProblem(),
        };
    }

    /// <summary>404 "match-not-found" — ids inexistentes ou que não se pertencem (mesmo tipo do módulo Matches).</summary>
    private ObjectResult MatchNotFoundProblem() => Problem(
        type: "https://fecha11.app/errors/match-not-found",
        title: "Partida não encontrada",
        detail: "A partida informada não existe.",
        statusCode: StatusCodes.Status404NotFound);

    /// <summary>409 "occurrence-closed" (R2) — partida/ocorrência cancelada ou já iniciada.</summary>
    private ObjectResult OccurrenceClosedProblem() => Problem(
        type: "https://fecha11.app/errors/occurrence-closed",
        title: "Partida encerrada",
        detail: "Essa partida foi cancelada ou já começou, então não dá mais pra pedir vaga.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "already-reserved" (R4) — o usuário já tem reserva ativa (pendente ou confirmada).</summary>
    private ObjectResult AlreadyReservedProblem() => Problem(
        type: "https://fecha11.app/errors/already-reserved",
        title: "Você já pediu vaga",
        detail: "Você já tem uma reserva nessa partida.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "occurrence-full" (R6) — aprovação automática e sem vagas (sem lista de espera).</summary>
    private ObjectResult OccurrenceFullProblem() => Problem(
        type: "https://fecha11.app/errors/occurrence-full",
        title: "Partida lotada",
        detail: "As vagas dessa partida acabaram.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>422 "age-not-allowed" (R3) — idade na data da partida fora da faixa etária.</summary>
    private ObjectResult AgeNotAllowedProblem() => Problem(
        type: "https://fecha11.app/errors/age-not-allowed",
        title: "Faixa etária não permitida",
        detail: "Sua idade, na data da partida, está fora da faixa etária dessa partida.",
        statusCode: StatusCodes.Status422UnprocessableEntity);

    /// <summary>422 "birth-date-required" (R3/P1) — partida com faixa etária e usuário sem data de nascimento.</summary>
    private ObjectResult BirthDateRequiredProblem() => Problem(
        type: "https://fecha11.app/errors/birth-date-required",
        title: "Data de nascimento necessária",
        detail: "Essa partida tem faixa etária. Informe sua data de nascimento no perfil para pedir vaga.",
        statusCode: StatusCodes.Status422UnprocessableEntity);
}

/// <summary>Corpo do <c>201</c> de solicitação de reserva.</summary>
public sealed record ReservationResponse(Guid ReservationId, string Status);
