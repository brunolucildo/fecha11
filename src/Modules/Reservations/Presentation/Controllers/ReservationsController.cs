using System.Security.Claims;
using Fecha11.Modules.Reservations.Application;
using Fecha11.Modules.Reservations.Domain;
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
public sealed class ReservationsController(
    RequestReservationUseCase requestReservationUseCase,
    ReviewReservationUseCase reviewReservationUseCase,
    ListReservationsUseCase listReservationsUseCase,
    JoinWaitlistUseCase joinWaitlistUseCase,
    SetPaymentStatusUseCase setPaymentStatusUseCase,
    GetPaymentSummaryUseCase getPaymentSummaryUseCase) : ControllerBase
{
    /// <summary>
    /// Organizador lista solicitações (<c>status=Pending</c>, padrão) ou
    /// participantes (<c>status=Confirmed</c>) ou a fila de espera
    /// (<c>status=Waitlisted</c>, FIFO) da ocorrência (spec 0011, R1; spec 0017),
    /// paginado (<c>page</c>/<c>pageSize</c>, padrão 20, máx 50). <c>status</c> fora de
    /// <c>Pending</c>/<c>Confirmed</c>/<c>Waitlisted</c> é <c>400</c>; <c>page</c>/<c>pageSize</c>
    /// inválidos são normalizados como na listagem de partidas. Só o
    /// <c>displayName</c> do solicitante é exposto.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(ListReservationsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> List(
        Guid id,
        Guid occurrenceId,
        [FromQuery] string? status = null,
        [FromQuery] string? page = null,
        [FromQuery] string? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        MatchReservationStatus parsedStatus;
        if (status is null || status == nameof(MatchReservationStatus.Pending))
        {
            parsedStatus = MatchReservationStatus.Pending;
        }
        else if (status == nameof(MatchReservationStatus.Confirmed))
        {
            parsedStatus = MatchReservationStatus.Confirmed;
        }
        else if (status == nameof(MatchReservationStatus.Waitlisted))
        {
            parsedStatus = MatchReservationStatus.Waitlisted;
        }
        else
        {
            ModelState.AddModelError(nameof(status), "O status deve ser Pending, Confirmed ou Waitlisted.");
            return ValidationProblem(ModelState);
        }

        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var parsedPage = int.TryParse(page, out var pageValue) ? pageValue : 1;
        var parsedPageSize = int.TryParse(pageSize, out var pageSizeValue) ? pageSizeValue : 0;

        var result = await listReservationsUseCase.ExecuteAsync(
            new ListReservationsInput(id, occurrenceId, userId, parsedStatus, parsedPage, parsedPageSize),
            cancellationToken);

        return result.Outcome switch
        {
            ListReservationsOutcome.Found => Ok(new ListReservationsResponse(
                result.Items
                    .Select(item => new ReservationListItemResponse(
                        item.ReservationId,
                        item.DisplayName,
                        item.Status.ToString(),
                        item.CreatedAt,
                        item.IsOrganizer,
                        item.PaymentStatus?.ToString(),
                        item.PhotoUrl))
                    .ToList(),
                result.Page,
                result.PageSize,
                result.HasNextPage)),
            ListReservationsOutcome.NotOrganizer => NotOrganizerListProblem(),
            _ => MatchNotFoundProblem(),
        };
    }

    /// <summary>
    /// Resumo de pagamento da ocorrência para o organizador (spec 0028, R4): pagos, pendentes e valores
    /// (preço atual × quantidade). <c>applicable: false</c> em partida gratuita. Nunca contém <c>userId</c>.
    /// </summary>
    [HttpGet("payment-summary")]
    [ProducesResponseType(typeof(PaymentSummaryResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PaymentSummary(Guid id, Guid occurrenceId, CancellationToken cancellationToken)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var result = await getPaymentSummaryUseCase.ExecuteAsync(id, occurrenceId, userId, cancellationToken);

        return result.Outcome switch
        {
            GetPaymentSummaryOutcome.Found => Ok(new PaymentSummaryResponse(
                result.Summary!.Applicable,
                result.Summary.PricePerParticipant,
                result.Summary.PaidCount,
                result.Summary.PendingCount,
                result.Summary.AmountPaid,
                result.Summary.AmountPending)),
            GetPaymentSummaryOutcome.NotOrganizer => Problem(
                type: "https://fecha11.app/errors/not-organizer",
                title: "Acesso negado",
                detail: "Só o organizador da partida pode ver o resumo de pagamento.",
                statusCode: StatusCodes.Status403Forbidden),
            _ => MatchNotFoundProblem(),
        };
    }

    /// <summary>
    /// Organizador marca (<c>Paid</c>) ou reverte (<c>Pending</c>) o pagamento, combinado fora do app, de um
    /// participante confirmado (spec 0028, R1/R2/R5). Idempotente; não notifica. Ordem dos erros:
    /// <c>400</c>, <c>404</c>, <c>403</c>, <c>409 occurrence-cancelled</c>, <c>409 payment-not-applicable</c>,
    /// <c>409 reservation-not-confirmed</c>.
    /// </summary>
    [HttpPatch("{reservationId:guid}/payment-status")]
    [ProducesResponseType(typeof(PaymentStatusResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetPaymentStatus(
        Guid id,
        Guid occurrenceId,
        Guid reservationId,
        [FromBody] SetPaymentStatusRequest? request,
        CancellationToken cancellationToken)
    {
        ReservationPaymentStatus? parsed = request?.Status switch
        {
            nameof(ReservationPaymentStatus.Paid) => ReservationPaymentStatus.Paid,
            nameof(ReservationPaymentStatus.Pending) => ReservationPaymentStatus.Pending,
            _ => null,
        };
        if (parsed is null)
        {
            ModelState.AddModelError(nameof(request.Status), "O status deve ser Paid ou Pending.");
            return ValidationProblem(ModelState);
        }

        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var result = await setPaymentStatusUseCase.ExecuteAsync(
            new SetPaymentStatusInput(id, occurrenceId, reservationId, userId, parsed.Value),
            cancellationToken);

        return result.Outcome switch
        {
            SetPaymentStatusOutcome.Completed => Ok(new PaymentStatusResponse(reservationId, result.Status!.Value.ToString())),
            SetPaymentStatusOutcome.NotOrganizer => Problem(
                type: "https://fecha11.app/errors/not-organizer",
                title: "Acesso negado",
                detail: "Só o organizador da partida pode registrar o pagamento.",
                statusCode: StatusCodes.Status403Forbidden),
            SetPaymentStatusOutcome.OccurrenceCancelled => Problem(
                type: "https://fecha11.app/errors/occurrence-cancelled",
                title: "Partida cancelada",
                detail: "A partida ou a data foi cancelada, então o pagamento não pode mais ser alterado.",
                statusCode: StatusCodes.Status409Conflict),
            SetPaymentStatusOutcome.PaymentNotApplicable => Problem(
                type: "https://fecha11.app/errors/payment-not-applicable",
                title: "Sem controle de pagamento",
                detail: "Partidas gratuitas e a reserva do organizador não têm controle de pagamento.",
                statusCode: StatusCodes.Status409Conflict),
            SetPaymentStatusOutcome.ReservationNotConfirmed => ReservationNotConfirmedProblem(),
            _ => ReservationNotFoundProblem(),
        };
    }

    /// <summary>403 "not-organizer" (R8) ao listar — mesmo tipo do módulo Matches.</summary>
    private ObjectResult NotOrganizerListProblem() => Problem(
        type: "https://fecha11.app/errors/not-organizer",
        title: "Acesso negado",
        detail: "Só o organizador da partida pode ver as reservas.",
        statusCode: StatusCodes.Status403Forbidden);

    /// <summary>
    /// Organizador aprova uma reserva <c>Pending</c> (spec 0011, R2/R3/R5).
    /// <c>200</c> com o novo status; <c>404</c>/<c>403</c>/<c>409</c>/<c>422</c>
    /// conforme a ordem de checagens do plano.
    /// </summary>
    [HttpPost("{reservationId:guid}/approve")]
    [ProducesResponseType(typeof(ReservationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<IActionResult> Approve(Guid id, Guid occurrenceId, Guid reservationId, CancellationToken cancellationToken) =>
        Review(ReviewReservationAction.Approve, id, occurrenceId, reservationId, cancellationToken);

    /// <summary>Organizador rejeita uma reserva <c>Pending</c> (spec 0011, R4/R5); não altera vagas.</summary>
    [HttpPost("{reservationId:guid}/reject")]
    [ProducesResponseType(typeof(ReservationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> Reject(Guid id, Guid occurrenceId, Guid reservationId, CancellationToken cancellationToken) =>
        Review(ReviewReservationAction.Reject, id, occurrenceId, reservationId, cancellationToken);

    /// <summary>
    /// Dono da reserva cancela a própria reserva (spec 0011, R6/R11); repetir é
    /// idempotente (<c>200</c>). Libera a vaga quando estava <c>Confirmed</c>.
    /// </summary>
    [HttpPost("{reservationId:guid}/cancel")]
    [ProducesResponseType(typeof(ReservationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> Cancel(Guid id, Guid occurrenceId, Guid reservationId, CancellationToken cancellationToken) =>
        Review(ReviewReservationAction.Cancel, id, occurrenceId, reservationId, cancellationToken);

    /// <summary>Organizador remove uma reserva <c>Confirmed</c> de outro usuário (spec 0011, R7/R11); libera a vaga.</summary>
    [HttpPost("{reservationId:guid}/remove")]
    [ProducesResponseType(typeof(ReservationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> Remove(Guid id, Guid occurrenceId, Guid reservationId, CancellationToken cancellationToken) =>
        Review(ReviewReservationAction.Remove, id, occurrenceId, reservationId, cancellationToken);

    /// <summary>
    /// Organizador convida alguém da lista de espera (spec 0017, R4/R5):
    /// <c>Waitlisted</c> para <c>Confirmed</c> com a mesma trava de capacidade
    /// da aprovação; a escolha é livre (não precisa ser o primeiro da fila).
    /// </summary>
    [HttpPost("waitlist/{reservationId:guid}/invite")]
    [ProducesResponseType(typeof(ReservationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public Task<IActionResult> Invite(Guid id, Guid occurrenceId, Guid reservationId, CancellationToken cancellationToken) =>
        Review(ReviewReservationAction.Invite, id, occurrenceId, reservationId, cancellationToken);

    /// <summary>
    /// Dono sai da lista de espera (spec 0017, R6); não altera vagas e vale
    /// mesmo com a ocorrência encerrada. Repetir é idempotente (<c>200</c>).
    /// </summary>
    [HttpPost("waitlist/{reservationId:guid}/leave")]
    [ProducesResponseType(typeof(ReservationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> Leave(Guid id, Guid occurrenceId, Guid reservationId, CancellationToken cancellationToken) =>
        Review(ReviewReservationAction.Leave, id, occurrenceId, reservationId, cancellationToken);

    private async Task<IActionResult> Review(
        ReviewReservationAction action,
        Guid matchId,
        Guid occurrenceId,
        Guid reservationId,
        CancellationToken cancellationToken)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var result = await reviewReservationUseCase.ExecuteAsync(
            new ReviewReservationInput(action, matchId, occurrenceId, reservationId, userId),
            cancellationToken);

        return result.Outcome switch
        {
            ReviewReservationOutcome.Completed => Ok(new ReservationResponse(reservationId, result.Status!.Value.ToString())),
            ReviewReservationOutcome.NotOrganizer => NotOrganizerProblem(action),
            ReviewReservationOutcome.NotReservationOwner => NotReservationOwnerProblem(),
            ReviewReservationOutcome.CannotRemoveOrganizer => CannotRemoveOrganizerProblem(),
            ReviewReservationOutcome.ReservationNotPending => ReservationNotPendingProblem(),
            ReviewReservationOutcome.ReservationNotActive => ReservationNotActiveProblem(),
            ReviewReservationOutcome.ReservationNotConfirmed => ReservationNotConfirmedProblem(),
            ReviewReservationOutcome.ReservationNotWaitlisted => ReservationNotWaitlistedProblem(),
            ReviewReservationOutcome.OccurrenceClosed => ReviewOccurrenceClosedProblem(action),
            ReviewReservationOutcome.OccurrenceFull => OccurrenceFullProblem(),
            ReviewReservationOutcome.AgeNotAllowed => AgeNotAllowedProblem(),
            ReviewReservationOutcome.BirthDateRequired => BirthDateRequiredProblem(),
            _ => ReservationNotFoundProblem(),
        };
    }

    /// <summary>404 "reservation-not-found" — reserva inexistente ou de outra ocorrência/partida.</summary>
    private ObjectResult ReservationNotFoundProblem() => Problem(
        type: "https://fecha11.app/errors/reservation-not-found",
        title: "Reserva não encontrada",
        detail: "A reserva informada não existe.",
        statusCode: StatusCodes.Status404NotFound);

    /// <summary>403 "not-organizer" (R8) — mesmo tipo do módulo Matches.</summary>
    private ObjectResult NotOrganizerProblem(ReviewReservationAction action) => Problem(
        type: "https://fecha11.app/errors/not-organizer",
        title: "Acesso negado",
        detail: action == ReviewReservationAction.Remove
            ? "Só o organizador da partida pode remover participantes."
            : action == ReviewReservationAction.Invite
                ? "Só o organizador da partida pode convidar da lista de espera."
                : "Só o organizador da partida pode aprovar ou rejeitar reservas.",
        statusCode: StatusCodes.Status403Forbidden);

    /// <summary>403 "not-reservation-owner" (R8) — só o dono cancela a própria reserva.</summary>
    private ObjectResult NotReservationOwnerProblem() => Problem(
        type: "https://fecha11.app/errors/not-reservation-owner",
        title: "Acesso negado",
        detail: "Só quem fez a reserva pode cancelá-la ou sair da lista de espera.",
        statusCode: StatusCodes.Status403Forbidden);

    /// <summary>409 "cannot-remove-organizer" (R7) — o organizador não é removido da própria partida.</summary>
    private ObjectResult CannotRemoveOrganizerProblem() => Problem(
        type: "https://fecha11.app/errors/cannot-remove-organizer",
        title: "Organizador não pode ser removido",
        detail: "O organizador não pode ser removido da própria partida. Cancele a reserva dele no lugar.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "reservation-not-active" (R10) — rejeitada ou removida não pode ser cancelada.</summary>
    private ObjectResult ReservationNotActiveProblem() => Problem(
        type: "https://fecha11.app/errors/reservation-not-active",
        title: "Reserva não está ativa",
        detail: "Essa reserva já foi rejeitada ou removida, então não dá pra cancelar.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "reservation-not-confirmed" (R7/R10) — só reserva confirmada pode ser removida.</summary>
    private ObjectResult ReservationNotConfirmedProblem() => Problem(
        type: "https://fecha11.app/errors/reservation-not-confirmed",
        title: "Reserva não confirmada",
        detail: "Só dá pra remover uma reserva confirmada. Para um pedido pendente, use rejeitar.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "reservation-not-waitlisted" (spec 0017, R4/R6) — a reserva não está mais na lista de espera.</summary>
    private ObjectResult ReservationNotWaitlistedProblem() => Problem(
        type: "https://fecha11.app/errors/reservation-not-waitlisted",
        title: "Reserva fora da lista de espera",
        detail: "Essa reserva não está mais na lista de espera.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "reservation-not-pending" (R10) — a reserva já foi decidida.</summary>
    private ObjectResult ReservationNotPendingProblem() => Problem(
        type: "https://fecha11.app/errors/reservation-not-pending",
        title: "Reserva já decidida",
        detail: "Essa reserva não está mais pendente.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "occurrence-closed" (R5/R11) das ações de revisão, cancelamento e remoção.</summary>
    private ObjectResult ReviewOccurrenceClosedProblem(ReviewReservationAction action) => Problem(
        type: "https://fecha11.app/errors/occurrence-closed",
        title: "Partida encerrada",
        detail: action is ReviewReservationAction.Cancel or ReviewReservationAction.Remove
            ? "Essa partida foi cancelada ou já começou, então não dá mais pra cancelar ou remover reservas."
            : "Essa partida foi cancelada ou já começou, então não dá mais pra aprovar ou rejeitar reservas.",
        statusCode: StatusCodes.Status409Conflict);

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
            RequestReservationOutcome.AlreadyWaitlisted => AlreadyWaitlistedProblem(),
            RequestReservationOutcome.OccurrenceFull => OccurrenceFullProblem(),
            RequestReservationOutcome.AgeNotAllowed => AgeNotAllowedProblem(),
            RequestReservationOutcome.BirthDateRequired => BirthDateRequiredProblem(),
            _ => MatchNotFoundProblem(),
        };
    }

    /// <summary>
    /// Usuário entra na lista de espera de uma ocorrência lotada (spec 0017,
    /// R1/R2/R7), em qualquer modo de aprovação. <c>201</c> com status
    /// <c>Waitlisted</c>; não consome vaga. <c>404</c> para ids inexistentes ou
    /// que não se pertencem; <c>409</c> para conflitos de estado (inclusive
    /// <c>seats-available</c>: há vaga, peça normalmente); <c>422</c> para
    /// idade/data de nascimento.
    /// </summary>
    [HttpPost("waitlist")]
    [ProducesResponseType(typeof(ReservationResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> JoinWaitlist(Guid id, Guid occurrenceId, CancellationToken cancellationToken)
    {
        var userId = Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        var result = await joinWaitlistUseCase.ExecuteAsync(
            new JoinWaitlistInput(id, occurrenceId, userId),
            cancellationToken);

        return result.Outcome switch
        {
            JoinWaitlistOutcome.Created => StatusCode(
                StatusCodes.Status201Created,
                new ReservationResponse(result.Reservation!.Id, result.Reservation.Status.ToString())),
            JoinWaitlistOutcome.OccurrenceClosed => OccurrenceClosedProblem(),
            JoinWaitlistOutcome.AlreadyReserved => AlreadyReservedProblem(),
            JoinWaitlistOutcome.AlreadyWaitlisted => AlreadyWaitlistedProblem(),
            JoinWaitlistOutcome.AgeNotAllowed => AgeNotAllowedProblem(),
            JoinWaitlistOutcome.BirthDateRequired => BirthDateRequiredProblem(),
            JoinWaitlistOutcome.SeatsAvailable => SeatsAvailableProblem(),
            _ => MatchNotFoundProblem(),
        };
    }

    /// <summary>409 "already-waitlisted" (spec 0017, R7) — o usuário já está na lista de espera.</summary>
    private ObjectResult AlreadyWaitlistedProblem() => Problem(
        type: "https://fecha11.app/errors/already-waitlisted",
        title: "Você já está na lista de espera",
        detail: "Você já está na lista de espera dessa partida. Saia da lista para pedir vaga ou aguarde o convite.",
        statusCode: StatusCodes.Status409Conflict);

    /// <summary>409 "seats-available" (spec 0017, R2) — há vaga, então não há por que esperar.</summary>
    private ObjectResult SeatsAvailableProblem() => Problem(
        type: "https://fecha11.app/errors/seats-available",
        title: "Ainda há vaga",
        detail: "Essa partida ainda tem vaga. Peça sua vaga normalmente.",
        statusCode: StatusCodes.Status409Conflict);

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

    /// <summary>409 "occurrence-full" (R6) — aprovação automática e sem vagas (a espera é opt-in, em rota própria).</summary>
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

/// <summary>Item de <c>GET .../reservations</c>; nunca contém <c>userId</c>, e-mail, telefone nem data de nascimento.</summary>
public sealed record ReservationListItemResponse(
    Guid ReservationId,
    string DisplayName,
    string Status,
    DateTimeOffset CreatedAt,
    bool IsOrganizer,
    string? PaymentStatus,
    string? PhotoUrl);

/// <summary>Corpo do <c>200</c> de <c>GET .../reservations</c> (paginação <c>page</c>/<c>pageSize</c>, padrão 20, máx 50).</summary>
public sealed record ListReservationsResponse(
    IReadOnlyList<ReservationListItemResponse> Items,
    int Page,
    int PageSize,
    bool HasNextPage);

/// <summary>Corpo do <c>PATCH .../payment-status</c>: <c>Paid</c> ou <c>Pending</c>.</summary>
public sealed record SetPaymentStatusRequest(string? Status);

/// <summary>Corpo do <c>200</c> do <c>PATCH .../payment-status</c>; nunca contém <c>userId</c>.</summary>
public sealed record PaymentStatusResponse(Guid ReservationId, string PaymentStatus);

/// <summary>Corpo do <c>200</c> de <c>GET .../reservations/payment-summary</c> (spec 0028).</summary>
public sealed record PaymentSummaryResponse(
    bool Applicable,
    decimal? PricePerParticipant,
    int PaidCount,
    int PendingCount,
    decimal AmountPaid,
    decimal AmountPending);
