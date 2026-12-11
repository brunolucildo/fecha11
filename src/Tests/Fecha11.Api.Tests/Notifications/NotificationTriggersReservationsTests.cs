using System.Net;
using Fecha11.Api.Tests.Matches;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Notifications.NotificationTestSupport;

namespace Fecha11.Api.Tests.Notifications;

/// <summary>
/// Gatilhos de notificação de Reservations (spec 0018, R1–R4 e R8) por HTTP
/// real contra Postgres: tipo, destinatário, ator e payload de cada evento; e
/// que nada é criado em idempotência, conflito, transição inválida, entrada
/// e saída da lista de espera, nem quando a operação falha (atomicidade).
/// </summary>
public sealed class NotificationTriggersReservationsTests
{
    private const string Prefix = "not-res";

    // ---------------------------------------------------------------------
    // R1 — pedido manual notifica o organizador, com link para #pedidos.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Manual_request_notifies_only_the_organizer_with_pedidos_link()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-r1-org");
        var emailPlayer = UniqueEmail($"{Prefix}-r1-p");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, playerToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            await ReservationTestSupport.SetBirthDateAsync(factory, playerId, WaitlistTestSupport.EligibleBirthDate);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);

            using (var response = await ReservationTestSupport.PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken))
            {
                Assert.Equal("Pending", (await ReservationTestSupport.ReadOutcomeAsync(response)).ReservationStatus);
            }

            var toOrganizer = await ReadForUserAsync(factory, orgId, NotificationTypes.ReservationRequested);
            var row = Assert.Single(toOrganizer);
            Assert.Equal(playerId.ToString(), row.Payload["actorUserId"]);
            Assert.Equal(fixture.MatchId.ToString(), row.Payload["matchId"]);
            Assert.Equal(fixture.OccurrenceId.ToString(), row.Payload["occurrenceId"]);
            Assert.Equal(0, await CountAsync(factory, playerId));

            using var feed = await GetJsonAsync(client, FeedPath, orgToken);
            var item = feed.RootElement.GetProperty("items")[0];
            Assert.Equal(NotificationTypes.ReservationRequested, item.GetProperty("type").GetString());
            Assert.Equal(
                $"/matches/{fixture.MatchId}?occurrenceId={fixture.OccurrenceId}#pedidos",
                item.GetProperty("link").GetString());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    // ---------------------------------------------------------------------
    // R2 — aprovação automática confirma para o solicitante (sem ator).
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Automatic_approval_notifies_requester_as_approved_without_actor()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-r2-org");
        var emailPlayer = UniqueEmail($"{Prefix}-r2-p");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, playerToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            await ReservationTestSupport.SetBirthDateAsync(factory, playerId, WaitlistTestSupport.EligibleBirthDate);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);

            using (var response = await ReservationTestSupport.PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken))
            {
                Assert.Equal("Confirmed", (await ReservationTestSupport.ReadOutcomeAsync(response)).ReservationStatus);
            }

            var approved = Assert.Single(await ReadForUserAsync(factory, playerId, NotificationTypes.ReservationApproved));
            Assert.False(approved.Payload.ContainsKey("actorUserId"));
            Assert.Equal(fixture.OccurrenceId.ToString(), approved.Payload["occurrenceId"]);
            Assert.Equal(0, await CountAsync(factory, orgId, NotificationTypes.ReservationRequested));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    [Fact]
    public async Task Organizer_approval_notifies_requester_with_organizer_as_actor()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-appr-org");
        var emailPlayer = UniqueEmail($"{Prefix}-appr-p");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            using (var response = await ReviewReservationTestSupport.PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            var approved = Assert.Single(await ReadForUserAsync(factory, playerId, NotificationTypes.ReservationApproved));
            Assert.Equal(orgId.ToString(), approved.Payload["actorUserId"]);
            Assert.Equal(fixture.MatchId.ToString(), approved.Payload["matchId"]);
            Assert.Equal(0, await CountAsync(factory, orgId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    // ---------------------------------------------------------------------
    // R3 — recusa notifica o solicitante.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Rejection_notifies_requester_with_organizer_as_actor()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-rej-org");
        var emailPlayer = UniqueEmail($"{Prefix}-rej-p");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            using (var response = await ReviewReservationTestSupport.PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            var rejected = Assert.Single(await ReadForUserAsync(factory, playerId, NotificationTypes.ReservationRejected));
            Assert.Equal(orgId.ToString(), rejected.Payload["actorUserId"]);
            Assert.Equal(fixture.OccurrenceId.ToString(), rejected.Payload["occurrenceId"]);
            Assert.Equal(1, await CountAsync(factory, playerId));
            Assert.Equal(0, await CountAsync(factory, orgId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    // ---------------------------------------------------------------------
    // R4 — cancelamento pelo dono de reserva Confirmed notifica o organizador.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Participant_cancelling_confirmed_seat_notifies_organizer_and_repeat_creates_nothing()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-can-org");
        var emailPlayer = UniqueEmail($"{Prefix}-can-p");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, playerToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            var cancelPath = ReservationTestSupport.ReservationsPath(fixture.MatchId, fixture.OccurrenceId) + $"/{reservationId}/cancel";

            using (var first = await PostAsync(client, cancelPath, playerToken))
            {
                Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            }

            var row = Assert.Single(await ReadForUserAsync(factory, orgId, NotificationTypes.ReservationCancelledByParticipant));
            Assert.Equal(playerId.ToString(), row.Payload["actorUserId"]);
            Assert.Equal(fixture.OccurrenceId.ToString(), row.Payload["occurrenceId"]);

            // 2ª chamada: a reserva já está cancelada; nada novo é criado.
            using (await PostAsync(client, cancelPath, playerToken))
            {
            }

            Assert.Equal(1, await CountAsync(factory, orgId, NotificationTypes.ReservationCancelledByParticipant));
            Assert.Equal(1, await CountAsync(factory, orgId));
            Assert.Equal(0, await CountAsync(factory, playerId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    [Fact]
    public async Task Participant_cancelling_pending_request_does_not_notify_organizer()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-canp-org");
        var emailPlayer = UniqueEmail($"{Prefix}-canp-p");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, playerToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            using (var response = await PostAsync(
                client,
                ReservationTestSupport.ReservationsPath(fixture.MatchId, fixture.OccurrenceId) + $"/{reservationId}/cancel",
                playerToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(0, await CountAsync(factory, orgId));
            Assert.Equal(0, await CountAsync(factory, playerId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    [Fact]
    public async Task Organizer_cancelling_own_seat_does_not_notify_itself()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-self-org");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var orgReservationId = await ReadReservationIdAsync(factory, fixture.OccurrenceId, orgId);

            using (var response = await PostAsync(
                client,
                ReservationTestSupport.ReservationsPath(fixture.MatchId, fixture.OccurrenceId) + $"/{orgReservationId}/cancel",
                orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            Assert.Equal(0, await CountAsync(factory, orgId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // R4 — remover notifica o participante removido.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Removal_notifies_the_removed_participant_with_organizer_as_actor()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-rm-org");
        var emailPlayer = UniqueEmail($"{Prefix}-rm-p");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            using (var response = await ReviewReservationTestSupport.PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            var removed = Assert.Single(await ReadForUserAsync(factory, playerId, NotificationTypes.ReservationRemoved));
            Assert.Equal(orgId.ToString(), removed.Payload["actorUserId"]);
            Assert.Equal(0, await CountAsync(factory, orgId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    // ---------------------------------------------------------------------
    // R8 — convite da lista de espera notifica o convidado; entrar e sair não notificam.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Waitlist_invite_notifies_invited_user_while_join_and_leave_notify_nobody()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-wl-org");
        var emailPlayer = UniqueEmail($"{Prefix}-wl-p");
        var emailJoiner = UniqueEmail($"{Prefix}-wl-j");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, playerToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            var (joinerId, joinerToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailJoiner);
            await ReservationTestSupport.SetBirthDateAsync(factory, playerId, WaitlistTestSupport.EligibleBirthDate);
            await ReservationTestSupport.SetBirthDateAsync(factory, joinerId, WaitlistTestSupport.EligibleBirthDate);

            // Ocorrência lotada (só o organizador): entrar na espera é permitido.
            var fixture = await WaitlistTestSupport.FullAsync(factory, orgId, MatchApprovalMode.Manual);

            using (var join = await WaitlistTestSupport.JoinAsync(client, fixture.MatchId, fixture.OccurrenceId, joinerToken))
            {
                Assert.Equal(HttpStatusCode.Created, join.StatusCode);
            }

            Assert.Equal(0, await CountAsync(factory, orgId));
            Assert.Equal(0, await CountAsync(factory, joinerId));

            var joinerReservationId = await ReadReservationIdAsync(factory, fixture.OccurrenceId, joinerId);
            using (var leave = await WaitlistTestSupport.LeaveAsync(client, fixture.MatchId, fixture.OccurrenceId, joinerReservationId, joinerToken))
            {
                Assert.Equal(HttpStatusCode.OK, leave.StatusCode);
            }

            Assert.Equal(0, await CountAsync(factory, orgId));
            Assert.Equal(0, await CountAsync(factory, joinerId));

            // Convite: alguém da fila (playerId) é convidado depois de abrir uma vaga.
            var waitlistedId = await WaitlistTestSupport.AddWaitlistedAsync(factory, fixture.OccurrenceId, playerId);
            await ReviewReservationTestSupport.CancelOrganizerSeatAsync(factory, fixture.OccurrenceId, orgId);

            using (var invite = await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, waitlistedId, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, invite.StatusCode);
            }

            var invited = Assert.Single(await ReadForUserAsync(factory, playerId, NotificationTypes.WaitlistInvited));
            Assert.Equal(orgId.ToString(), invited.Payload["actorUserId"]);
            Assert.Equal(fixture.OccurrenceId.ToString(), invited.Payload["occurrenceId"]);
            Assert.Equal(0, await CountAsync(factory, orgId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
            await MatchCreationTests.CleanupAsync(factory, emailJoiner);
        }
    }

    // ---------------------------------------------------------------------
    // Nada é criado em conflito, transição inválida ou 422.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Conflicts_create_no_notification()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-409-org");
        var emailPlayer = UniqueEmail($"{Prefix}-409-p");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);

            // Lotada: aprovar um pendente dá occurrence-full.
            var full = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 1, approvalMode: MatchApprovalMode.Manual);
            var pendingId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, full.OccurrenceId, playerId, MatchReservationStatus.Pending);
            using (var response = await ReviewReservationTestSupport.PostReviewAsync(client, "approve", full.MatchId, full.OccurrenceId, pendingId, orgToken))
            {
                var outcome = await ReviewReservationTestSupport.ReadReviewOutcomeAsync(response);
                Assert.Equal(ReservationTestSupport.OccurrenceFullType, outcome.ProblemType);
            }

            // Aprovar algo que já está confirmado: reservation-not-pending.
            var open = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var confirmedId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, open.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            using (var response = await ReviewReservationTestSupport.PostReviewAsync(client, "approve", open.MatchId, open.OccurrenceId, confirmedId, orgToken))
            {
                var outcome = await ReviewReservationTestSupport.ReadReviewOutcomeAsync(response);
                Assert.Equal(ReviewReservationTestSupport.ReservationNotPendingType, outcome.ProblemType);
            }

            Assert.Equal(0, await CountAsync(factory, playerId));
            Assert.Equal(0, await CountAsync(factory, orgId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    // ---------------------------------------------------------------------
    // Atomicidade: se a notificação não puder ser gravada, a operação inteira é revertida.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Failing_notification_insert_rolls_back_approval_and_keeps_counts()
    {
        await using var factory = new NotificationTestFactory(faultyPublisher: true);
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-atom-org");
        var emailPlayer = UniqueEmail($"{Prefix}-atom-p");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 2, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);
            var before = await ReservationTestSupport.ReadStateAsync(factory, fixture.OccurrenceId);

            using (var response = await ReviewReservationTestSupport.PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, orgToken))
            {
                Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            }

            Assert.Equal(MatchReservationStatus.Pending, (await ReviewReservationTestSupport.ReadRowAsync(factory, reservationId)).Status);
            var after = await ReservationTestSupport.AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(before.ConfirmedCount, after.ConfirmedCount);
            Assert.Equal(1, after.ConfirmedCount);
            Assert.Equal(0, await CountAsync(factory, playerId));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    [Fact]
    public async Task Failing_notification_insert_rolls_back_a_new_request()
    {
        await using var factory = new NotificationTestFactory(faultyPublisher: true);
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-atomreq-org");
        var emailPlayer = UniqueEmail($"{Prefix}-atomreq-p");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, playerToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            await ReservationTestSupport.SetBirthDateAsync(factory, playerId, WaitlistTestSupport.EligibleBirthDate);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var before = await ReservationTestSupport.ReadStateAsync(factory, fixture.OccurrenceId);

            using (var response = await ReservationTestSupport.PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken))
            {
                Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            }

            Assert.Empty(await ReservationTestSupport.ReadUserStatusesAsync(factory, fixture.OccurrenceId, playerId));
            var after = await ReservationTestSupport.AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(before.ConfirmedCount, after.ConfirmedCount);
            Assert.Equal(before.Statuses.Count, after.Statuses.Count);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    // ---------------------------------------------------------------------
    // Concorrência: duas aprovações pela última vaga geram exatamente uma notificação de aprovação.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Two_approvals_for_last_seat_create_exactly_one_approved_notification()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-lock-org");
        var emailA = UniqueEmail($"{Prefix}-lock-a");
        var emailB = UniqueEmail($"{Prefix}-lock-b");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (userA, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailB);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 2, approvalMode: MatchApprovalMode.Manual);
            var reservationA = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, userA, MatchReservationStatus.Pending);
            var reservationB = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, userB, MatchReservationStatus.Pending);
            var connectionString = ReviewReservationConcurrencyTests.GetConnectionString(factory);

            // Trava externa na ocorrência: as duas aprovações ficam na fila até soltá-la.
            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await ReviewReservationConcurrencyTests.LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);
            var holderPid = await ReviewReservationConcurrencyTests.GetBackendPidAsync(holder, transaction);

            var pendingA = ReviewReservationTestSupport.PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationA, orgToken);
            var pendingB = ReviewReservationTestSupport.PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationB, orgToken);
            await ReviewReservationConcurrencyTests.WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);
            await transaction.CommitAsync();

            using var responseA = await pendingA.WaitAsync(TimeSpan.FromSeconds(60));
            using var responseB = await pendingB.WaitAsync(TimeSpan.FromSeconds(60));
            var outcomes = new[]
            {
                await ReviewReservationTestSupport.ReadReviewOutcomeAsync(responseA),
                await ReviewReservationTestSupport.ReadReviewOutcomeAsync(responseB),
            };

            Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.OK));
            Assert.Equal(1, outcomes.Count(o => o.Status == HttpStatusCode.Conflict));

            var approvals = await ReadForUsersAsync(factory, [userA, userB], NotificationTypes.ReservationApproved);
            Assert.Single(approvals);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailA);
            await MatchCreationTests.CleanupAsync(factory, emailB);
        }
    }

    // ---------------------------------------------------------------------
    // Auxiliares.
    // ---------------------------------------------------------------------

    private static async Task<Guid> ReadReservationIdAsync(WebApplicationFactory<Program> factory, Guid occurrenceId, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchReservation>()
            .AsNoTracking()
            .Where(r => r.OccurrenceId == occurrenceId && r.UserId == userId)
            .Select(r => r.Id)
            .SingleAsync();
    }
}
