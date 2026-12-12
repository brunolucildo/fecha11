using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Identity;
using Fecha11.Api.Tests.Matches;
using Fecha11.Api.Tests.Reservations;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Notifications.Application;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Notifications.Infrastructure.EmailSending;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Fecha11.Shared.Contracts.Users;
using Hangfire;
using Npgsql;
using Hangfire.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Notifications.NotificationTestSupport;

namespace Fecha11.Api.Tests.Notifications;

/// <summary>
/// Testes de integração do job de e-mail de notificações (spec 0019), contra o
/// Postgres real e o <see cref="FakeNotificationEmailSender"/>. Cobre: um e-mail
/// específico por tipo (gatilhos reais de 0018 ou lembrete via job), idempotência,
/// concorrência (SKIP LOCKED), retry com espera e falha definitiva (R4), skip de
/// destinatário não entregável e de tipo desconhecido, atomicidade com o negócio,
/// órfãos/TTL/legado, segurança do conteúdo, logs sem PII e o gatilho de dev.
/// </summary>
public sealed class SendNotificationEmailsJobTests
{
    private const string Prefix = "not-job";
    private const string MatchesPath = "/api/v1/matches";
    private const string DevRunPath = "/api/v1/dev/run-notification-emails";
    private const string MatchName = "Racha Teste";
    private const string ActorName = "Bia";
    private const string Footer = "Este é um aviso automático do Fecha11";

    // ---------------------------------------------------------------------
    // 1. R1/R2/R6: um e-mail específico por tipo, após o gatilho real.
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(NotificationTypes.ReservationRequested)]
    [InlineData(NotificationTypes.ReservationApproved)]
    [InlineData(NotificationTypes.ReservationRejected)]
    [InlineData(NotificationTypes.ReservationCancelledByParticipant)]
    [InlineData(NotificationTypes.ReservationRemoved)]
    [InlineData(NotificationTypes.MatchUpdated)]
    [InlineData(NotificationTypes.MatchCancelled)]
    [InlineData(NotificationTypes.MatchReminder)]
    [InlineData(NotificationTypes.WaitlistInvited)]
    public async Task Each_notification_type_sends_one_specific_email_after_its_real_trigger(string type)
    {
        var now = DateTimeOffset.UtcNow;
        await using var factory = type == NotificationTypes.MatchReminder
            ? new EmailJobTestFactory(new MatchCreationTests.FixedTimeProvider(now))
            : new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var scenario = await TriggerAsync(factory, client, type, now, emails);


            await RunJobAsync(factory);

            var row = Assert.Single(await ReadEntitiesAsync(factory, scenario.RecipientId, type));
            Assert.Equal(NotificationEmailStatus.Sent, row.EmailStatus);
            Assert.NotNull(row.EmailSentAt);
            Assert.Equal((short)1, row.EmailAttempts);

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            var sent = Assert.Single(fake.GetAll(scenario.RecipientEmail));
            var baseUrl = factory.Services.GetRequiredService<NotificationEmailOptions>().FrontendBaseUrl;
            AssertSpecificEmail(sent, scenario, baseUrl);
        }
        finally
        {
            foreach (var email in emails)
            {
                await MatchCreationTests.CleanupAsync(factory, email);
            }
        }
    }

    // ---------------------------------------------------------------------
    // 2. Idempotência e concorrência (SKIP LOCKED).
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Running_the_job_twice_does_not_resend()
    {
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-twice");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved);
            await InsertRowAsync(factory, userId, NotificationTypes.ReservationRejected);

            await RunJobAsync(factory);
            await RunJobAsync(factory);

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            Assert.Equal(2, fake.GetAll(email).Count);
            foreach (var row in await ReadAllForUserAsync(factory, userId))
            {
                Assert.Equal(NotificationEmailStatus.Sent, row.EmailStatus);
                Assert.Equal((short)1, row.EmailAttempts);
            }
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Concurrent_runs_send_each_notification_exactly_once()
    {
        // Lote pequeno + 8 execuções simultâneas: cada uma tenta reivindicar até 5.
        await using var factory = new EmailJobTestFactory(batchSize: 5);
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-conc");
        const int total = 30;

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            for (var i = 0; i < total; i++)
            {
                await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved, createdAt: DateTimeOffset.UtcNow.AddSeconds(-i));
            }

            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => RunJobAsync(factory)));

            // Drena o que sobrou (se alguma rodada não pegou itens), sequencialmente.
            for (var round = 0; round < 20 && (await ReadAllForUserAsync(factory, userId)).Any(r => r.EmailStatus == NotificationEmailStatus.Pending); round++)
            {
                await RunJobAsync(factory);
            }

            var rows = await ReadAllForUserAsync(factory, userId);
            Assert.Equal(total, rows.Count);
            Assert.All(rows, row =>
            {
                Assert.Equal(NotificationEmailStatus.Sent, row.EmailStatus);
                Assert.Equal((short)1, row.EmailAttempts);
            });

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            Assert.Equal(total, fake.GetAll(email).Count);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 3. R4: falha de envio não desfaz a ação de origem; retry com espera.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Transient_failure_keeps_origin_action_and_retries_with_backoff_until_failed()
    {
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var orgEmail = UniqueEmail($"{Prefix}-r4-org");
        var playerEmail = UniqueEmail($"{Prefix}-r4-p");
        var otherEmail = UniqueEmail($"{Prefix}-r4-o");
        var emails = new List<string> { orgEmail, playerEmail, otherEmail };

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, orgEmail);
            var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, playerEmail);
            var (otherId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, otherEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            using (var response = await ReviewReservationTestSupport.PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, orgToken))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            // Origem já respondeu OK: a reserva está confirmada, independentemente do e-mail.
            Assert.Equal(MatchReservationStatus.Confirmed, (await ReviewReservationTestSupport.ReadRowAsync(factory, reservationId)).Status);

            await InsertRowAsync(factory, otherId, NotificationTypes.ReservationApproved);

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            fake.FailWith = to => to.Equals(playerEmail, StringComparison.OrdinalIgnoreCase)
                ? new NotificationEmailSendException("falha simulada", isPermanent: false)
                : null;

            var beforeFirst = DateTimeOffset.UtcNow;
            // Tentativa 1: falha transitória -> volta a Pending com espera futura; o outro item sai.
            await RunJobAsync(factory);
            var playerRow = Assert.Single(await ReadEntitiesAsync(factory, playerId, NotificationTypes.ReservationApproved));
            Assert.Equal(NotificationEmailStatus.Pending, playerRow.EmailStatus);
            Assert.Equal((short)1, playerRow.EmailAttempts);
            Assert.NotNull(playerRow.EmailNextAttemptAt);
            Assert.True(playerRow.EmailNextAttemptAt > DateTimeOffset.UtcNow, "a próxima tentativa deve ser futura");
            Assert.InRange(playerRow.EmailNextAttemptAt!.Value - beforeFirst, TimeSpan.FromSeconds(59), TimeSpan.FromSeconds(90));
            Assert.Null(playerRow.EmailSentAt);

            var otherRow = Assert.Single(await ReadEntitiesAsync(factory, otherId, NotificationTypes.ReservationApproved));
            Assert.Equal(NotificationEmailStatus.Sent, otherRow.EmailStatus);
            Assert.Single(fake.GetAll(otherEmail));
            Assert.Equal(MatchReservationStatus.Confirmed, (await ReviewReservationTestSupport.ReadRowAsync(factory, reservationId)).Status);

            // Ainda dentro da espera: a rodada seguinte não reivindica o item.
            await RunJobAsync(factory);
            playerRow = Assert.Single(await ReadEntitiesAsync(factory, playerId, NotificationTypes.ReservationApproved));
            Assert.Equal((short)1, playerRow.EmailAttempts);

            var beforeSecond = DateTimeOffset.UtcNow;
            // Tentativa 2 (após a espera, simulada por SQL), ainda transitória.
            await SetNextAttemptAsync(factory, playerRow.Id, DateTimeOffset.UtcNow.AddSeconds(-1));
            await RunJobAsync(factory);
            playerRow = Assert.Single(await ReadEntitiesAsync(factory, playerId, NotificationTypes.ReservationApproved));
            Assert.Equal(NotificationEmailStatus.Pending, playerRow.EmailStatus);
            Assert.Equal((short)2, playerRow.EmailAttempts);
            Assert.True(playerRow.EmailNextAttemptAt > DateTimeOffset.UtcNow);
            Assert.InRange(playerRow.EmailNextAttemptAt!.Value - beforeSecond, TimeSpan.FromSeconds(299), TimeSpan.FromSeconds(330));

            // Tentativa 3 esgota o limite: Failed.
            await SetNextAttemptAsync(factory, playerRow.Id, DateTimeOffset.UtcNow.AddSeconds(-1));
            await RunJobAsync(factory);
            playerRow = Assert.Single(await ReadEntitiesAsync(factory, playerId, NotificationTypes.ReservationApproved));
            Assert.Equal(NotificationEmailStatus.Failed, playerRow.EmailStatus);
            Assert.Equal((short)3, playerRow.EmailAttempts);
            Assert.Null(playerRow.EmailSentAt);
            Assert.Empty(fake.GetAll(playerEmail));
        }
        finally
        {
            foreach (var email in emails)
            {
                await MatchCreationTests.CleanupAsync(factory, email);
            }
        }
    }

    [Fact]
    public async Task Permanent_failure_marks_failed_on_the_first_attempt()
    {
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-perm");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var id = await InsertRowAsync(factory, userId, NotificationTypes.ReservationRejected);

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            fake.FailWith = to => to.Equals(email, StringComparison.OrdinalIgnoreCase)
                ? new NotificationEmailSendException("recusa simulada", isPermanent: true)
                : null;

            await RunJobAsync(factory);

            var row = await ReadByIdAsync(factory, id);
            Assert.Equal(NotificationEmailStatus.Failed, row.EmailStatus);
            Assert.Equal((short)1, row.EmailAttempts);
            Assert.Null(row.EmailNextAttemptAt);
            Assert.Null(row.EmailSentAt);
            Assert.Empty(fake.GetAll(email));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // A1 (spec 0019, correção): cancelamento no meio do lote.
    // O que não foi tentado volta a Pending com a tentativa estornada e sem
    // espera; o item em voo fica Sending (órfão, at-most-once); a exceção é relançada.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Cancellation_during_send_releases_untried_items_and_leaves_the_inflight_one_as_orphan()
    {
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-cancel-send");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await InsertBatchAsync(factory, userId, 5);

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            using var cts = new CancellationTokenSource();
            var sendCalls = 0;
            fake.FailWith = to =>
            {
                if (!to.Equals(email, StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                // 2º envio deste destinatário: o host é desligado no meio do envio.
                if (Interlocked.Increment(ref sendCalls) == 2)
                {
                    cts.Cancel();
                    throw new OperationCanceledException(cts.Token);
                }

                return null;
            };

            await Assert.ThrowsAsync<OperationCanceledException>(() => RunJobWithTokenAsync(factory, cts.Token));

            var rows = OrderedByCreation(await ReadEntitiesAsync(factory, userId, NotificationTypes.ReservationApproved));
            Assert.Equal(5, rows.Count);

            Assert.Equal(NotificationEmailStatus.Sent, rows[0].EmailStatus);
            Assert.Equal((short)1, rows[0].EmailAttempts);
            Assert.NotNull(rows[0].EmailSentAt);

            // Em voo: órfão em Sending, com a tentativa contabilizada.
            Assert.Equal(NotificationEmailStatus.Sending, rows[1].EmailStatus);
            Assert.Equal((short)1, rows[1].EmailAttempts);
            Assert.Null(rows[1].EmailSentAt);

            // Não tentados: de volta a Pending, tentativa estornada, sem espera.
            foreach (var untried in rows.Skip(2))
            {
                Assert.Equal(NotificationEmailStatus.Pending, untried.EmailStatus);
                Assert.Equal((short)0, untried.EmailAttempts);
                Assert.Null(untried.EmailNextAttemptAt);
                Assert.Null(untried.EmailSentAt);
            }

            Assert.Single(fake.GetAll(email));

            // Nova rodada com token normal: envia os 3 restantes; o órfão ainda não expirou (15 min).
            await RunJobAsync(factory);

            rows = OrderedByCreation(await ReadEntitiesAsync(factory, userId, NotificationTypes.ReservationApproved));
            Assert.Equal(NotificationEmailStatus.Sending, rows[1].EmailStatus);
            foreach (var row in rows.Where((_, index) => index != 0 && index != 1))
            {
                Assert.Equal(NotificationEmailStatus.Sent, row.EmailStatus);
                Assert.Equal((short)1, row.EmailAttempts);
            }

            Assert.Equal(4, fake.GetAll(email).Count);

            // Só depois de 15 min em Sending o órfão vira Failed (sem reenvio).
            await SetClaimedAtAsync(factory, rows[1].Id, DateTimeOffset.UtcNow.AddMinutes(-16));
            await RunJobAsync(factory);

            var orphan = await ReadByIdAsync(factory, rows[1].Id);
            Assert.Equal(NotificationEmailStatus.Failed, orphan.EmailStatus);
            Assert.Equal((short)1, orphan.EmailAttempts);
            Assert.Null(orphan.EmailSentAt);
            Assert.Equal(4, fake.GetAll(email).Count);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancellation_between_items_releases_the_next_untried_item_too()
    {
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-cancel-gap");
        using var cts = new CancellationTokenSource();

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await InsertBatchAsync(factory, userId, 3);

            // O cancelamento chega durante o envio do 1º item (que termina bem); o 2º e o 3º nem foram tentados.
            factory.Services.GetRequiredService<FakeNotificationEmailSender>().FailWith = _ =>
            {
                cts.Cancel();
                return null;
            };

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunJobWithTokenAsync(factory, cts.Token));

            var rows = (await ReadAllForUserAsync(factory, userId)).OrderBy(r => r.CreatedAt).ToList();
            Assert.Equal(NotificationEmailStatus.Sent, rows[0].EmailStatus);
            Assert.All(rows.Skip(1), r =>
            {
                Assert.Equal(NotificationEmailStatus.Pending, r.EmailStatus);
                Assert.Equal((short)0, r.EmailAttempts);
            });
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Cancellation_during_recipient_lookup_releases_the_whole_batch_to_pending()
    {
        using var cts = new CancellationTokenSource();
        await using var factory = new EmailJobTestFactory(userEmailLookup: new CancellingEmailLookup(cts));
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-cancel-prep");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await InsertBatchAsync(factory, userId, 5);

            await Assert.ThrowsAsync<OperationCanceledException>(() => RunJobWithTokenAsync(factory, cts.Token));

            var rows = await ReadEntitiesAsync(factory, userId, NotificationTypes.ReservationApproved);
            Assert.Equal(5, rows.Count);
            Assert.All(rows, row =>
            {
                Assert.Equal(NotificationEmailStatus.Pending, row.EmailStatus);
                Assert.Equal((short)0, row.EmailAttempts);
                Assert.Null(row.EmailNextAttemptAt);
                Assert.Null(row.EmailSentAt);
            });

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            Assert.Empty(fake.GetAll(email));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // O1: nome de partida só com espaços e caracteres de controle vira "sem nome"
    // (fallback sem "A partida  foi", sem duplo espaço e sem exceção).
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData(NotificationTypes.MatchUpdated, "Uma partida em que você está foi atualizada")]
    [InlineData(NotificationTypes.MatchCancelled, "Uma partida em que você está foi cancelada")]
    public async Task Match_name_of_only_spaces_and_control_characters_falls_back_without_double_space(string type, string expectedSubject)
    {
        var now = DateTimeOffset.UtcNow;
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var scenario = await TriggerAsync(factory, client, type, now, emails);
            await SetMatchNameAsync(factory, scenario.MatchId, " \t\u0001\u0002 \r\n ");

            await RunJobAsync(factory);

            var row = Assert.Single(await ReadEntitiesAsync(factory, scenario.RecipientId, type));
            Assert.Equal(NotificationEmailStatus.Sent, row.EmailStatus);

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            var sent = Assert.Single(fake.GetAll(scenario.RecipientEmail));
            Assert.Equal(expectedSubject, sent.Subject);
            Assert.DoesNotContain("  ", sent.Subject);
            Assert.DoesNotContain("A partida  ", sent.HtmlBody);
            Assert.DoesNotContain("  ", sent.TextBody);
        }
        finally
        {
            foreach (var email in emails)
            {
                await MatchCreationTests.CleanupAsync(factory, email);
            }
        }
    }

    // ---------------------------------------------------------------------
    // 4. Skip: destinatário não entregável e tipo desconhecido.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Recipient_without_confirmed_email_and_unknown_type_are_skipped_without_sending()
    {
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var unconfirmedEmail = UniqueEmail($"{Prefix}-skip-pend");
        var verifiedEmail = UniqueEmail($"{Prefix}-skip-ok");

        try
        {
            var unconfirmedId = await MatchCreationTests.RegisterAsync(client, unconfirmedEmail);
            var (verifiedId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, verifiedEmail);

            var unconfirmedRowId = await InsertRowAsync(factory, unconfirmedId, NotificationTypes.ReservationApproved);
            var unknownRowId = await InsertRowAsync(factory, verifiedId, "Xyz");

            await RunJobAsync(factory);

            var unconfirmedRow = await ReadByIdAsync(factory, unconfirmedRowId);
            Assert.Equal(NotificationEmailStatus.Skipped, unconfirmedRow.EmailStatus);
            Assert.Null(unconfirmedRow.EmailSentAt);

            var unknownRow = await ReadByIdAsync(factory, unknownRowId);
            Assert.Equal(NotificationEmailStatus.Skipped, unknownRow.EmailStatus);
            Assert.Null(unknownRow.EmailSentAt);

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            Assert.Empty(fake.GetAll(unconfirmedEmail));
            Assert.Empty(fake.GetAll(verifiedEmail));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, unconfirmedEmail);
            await MatchCreationTests.CleanupAsync(factory, verifiedEmail);
        }
    }

    // ---------------------------------------------------------------------
    // 5. Atomicidade: conflito ou falha do negócio não deixa linha nem e-mail.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Business_conflicts_leave_no_notification_row_and_no_email()
    {
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var orgEmail = UniqueEmail($"{Prefix}-409-org");
        var playerEmail = UniqueEmail($"{Prefix}-409-p");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, orgEmail);
            var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, playerEmail);

            // Lotada: aprovar um pendente dá occurrence-full (409).
            var full = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 1, approvalMode: MatchApprovalMode.Manual);
            var pendingId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, full.OccurrenceId, playerId, MatchReservationStatus.Pending);
            using (var response = await ReviewReservationTestSupport.PostReviewAsync(client, "approve", full.MatchId, full.OccurrenceId, pendingId, orgToken))
            {
                Assert.Equal(ReservationTestSupport.OccurrenceFullType, (await ReviewReservationTestSupport.ReadReviewOutcomeAsync(response)).ProblemType);
            }

            // Já confirmada: aprovar de novo dá reservation-not-pending (409), sem notificação repetida.
            var open = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var confirmedId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, open.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
            using (var response = await ReviewReservationTestSupport.PostReviewAsync(client, "approve", open.MatchId, open.OccurrenceId, confirmedId, orgToken))
            {
                Assert.Equal(ReviewReservationTestSupport.ReservationNotPendingType, (await ReviewReservationTestSupport.ReadReviewOutcomeAsync(response)).ProblemType);
            }

            Assert.Empty(await ReadEntitiesAsync(factory, playerId, NotificationTypes.ReservationApproved));
            Assert.Empty(await ReadEntitiesAsync(factory, orgId, NotificationTypes.ReservationRequested));

            await RunJobAsync(factory);

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            Assert.Empty(fake.GetAll(playerEmail));
            Assert.Empty(fake.GetAll(orgEmail));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, orgEmail);
            await MatchCreationTests.CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Failing_notification_insert_rolls_back_the_approval_and_leaves_no_email()
    {
        await using var factory = new EmailJobTestFactory(faultyPublisher: true);
        using var client = factory.CreateClient();
        var orgEmail = UniqueEmail($"{Prefix}-rb-org");
        var playerEmail = UniqueEmail($"{Prefix}-rb-p");

        try
        {
            var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, orgEmail);
            var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            using (var response = await ReviewReservationTestSupport.PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, orgToken))
            {
                Assert.False(response.IsSuccessStatusCode);
            }

            Assert.Equal(MatchReservationStatus.Pending, (await ReviewReservationTestSupport.ReadRowAsync(factory, reservationId)).Status);
            Assert.Empty(await ReadEntitiesAsync(factory, playerId, NotificationTypes.ReservationApproved));

            await RunJobAsync(factory);

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            Assert.Empty(fake.GetAll(playerEmail));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, orgEmail);
            await MatchCreationTests.CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // 6. Órfãos, TTL, lembrete de ocorrência iniciada e linhas legadas.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Orphans_ttl_started_reminders_and_legacy_rows_follow_the_outbox_rules()
    {
        var now = DateTimeOffset.UtcNow;
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-ttl");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);

            var orphanId = await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved, NotificationEmailStatus.Sending, claimedAt: now.AddMinutes(-16));
            var recentSendingId = await InsertRowAsync(factory, userId, NotificationTypes.ReservationRejected, NotificationEmailStatus.Sending, claimedAt: now.AddMinutes(-1));
            var expiredId = await InsertRowAsync(factory, userId, NotificationTypes.ReservationRemoved, createdAt: now.AddHours(-25));

            var startedOccurrence = await ReservationTestSupport.InsertOccurrenceAsync(factory, userId, totalCapacity: 5, startsAt: now.AddHours(-1));
            var startedReminderId = await InsertRowAsync(
                factory,
                userId,
                NotificationTypes.MatchReminder,
                payload: new Dictionary<string, string>
                {
                    ["matchId"] = startedOccurrence.MatchId.ToString(),
                    ["occurrenceId"] = startedOccurrence.OccurrenceId.ToString(),
                });

            var futureOccurrence = await ReservationTestSupport.InsertOccurrenceAsync(factory, userId, totalCapacity: 5, startsAt: now.AddHours(10));
            var futureReminderId = await InsertRowAsync(
                factory,
                userId,
                NotificationTypes.MatchReminder,
                payload: new Dictionary<string, string>
                {
                    ["matchId"] = futureOccurrence.MatchId.ToString(),
                    ["occurrenceId"] = futureOccurrence.OccurrenceId.ToString(),
                });

            var legacyId = await InsertLegacyRowAsync(factory, userId, NotificationTypes.ReservationApproved);

            await RunJobAsync(factory);

            Assert.Equal(NotificationEmailStatus.Failed, (await ReadByIdAsync(factory, orphanId)).EmailStatus);
            Assert.Equal(NotificationEmailStatus.Sending, (await ReadByIdAsync(factory, recentSendingId)).EmailStatus);
            Assert.Equal(NotificationEmailStatus.Skipped, (await ReadByIdAsync(factory, expiredId)).EmailStatus);
            Assert.Equal(NotificationEmailStatus.Skipped, (await ReadByIdAsync(factory, startedReminderId)).EmailStatus);
            Assert.Equal(NotificationEmailStatus.Sent, (await ReadByIdAsync(factory, futureReminderId)).EmailStatus);
            Assert.Equal(NotificationEmailStatus.None, (await ReadByIdAsync(factory, legacyId)).EmailStatus);

            // Só o lembrete futuro foi enviado; nenhum dos outros virou e-mail.
            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            var sent = Assert.Single(fake.GetAll(email));
            Assert.Contains("começa em breve", sent.Subject);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 7. Segurança do conteúdo.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Dynamic_names_are_html_escaped_and_the_text_body_is_plain()
    {
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var scenario = await RequestAsync(factory, client, emails, "<script>alert(1)</script>", "\"><img src=x onerror=1>");

            await RunJobAsync(factory);

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            var sent = Assert.Single(fake.GetAll(scenario.RecipientEmail));

            Assert.DoesNotContain("<script>", sent.HtmlBody);
            Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", sent.HtmlBody);
            Assert.DoesNotContain("<img", sent.HtmlBody);
            Assert.Contains("&lt;img src=x onerror=1&gt;", sent.HtmlBody);

            // Texto puro: o nome aparece literal, sem tags.
            Assert.Contains("<script>alert(1)</script> pediu vaga em", sent.TextBody);
            Assert.Contains("\"><img src=x onerror=1>", sent.TextBody);

            AssertSingleLineSubject(sent.Subject);
            Assert.Contains(Footer, sent.TextBody);
            AssertNoOptOut(sent.HtmlBody + sent.TextBody);
        }
        finally
        {
            foreach (var email in emails)
            {
                await MatchCreationTests.CleanupAsync(factory, email);
            }
        }
    }

    [Fact]
    public async Task Subject_drops_line_breaks_and_is_bounded_to_150_characters()
    {
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var actor = new string('B', 100);
            var matchName = "Racha\r\nBcc: spam@exemplo.com " + new string('A', 70);
            var scenario = await RequestAsync(factory, client, emails, actor, matchName);

            await RunJobAsync(factory);

            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            var sent = Assert.Single(fake.GetAll(scenario.RecipientEmail));

            AssertSingleLineSubject(sent.Subject);
            Assert.True(sent.Subject.Length <= 150, $"assunto com {sent.Subject.Length} caracteres");
            Assert.Contains("Racha Bcc: spam@exemplo.com", sent.Subject);
        }
        finally
        {
            foreach (var email in emails)
            {
                await MatchCreationTests.CleanupAsync(factory, email);
            }
        }
    }

    // ---------------------------------------------------------------------
    // 8. Logs sem e-mail, assunto ou corpo.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Logs_never_contain_recipient_address_or_subject()
    {
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();

        try
        {
            var scenario = await RequestAsync(factory, client, emails, ActorName, MatchName);

            // Um item que falha de forma transitória, para também haver log de aviso.
            var playerEmail = UniqueEmail($"{Prefix}-log-p");
            emails.Add(playerEmail);
            var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, playerEmail);
            await InsertRowAsync(factory, playerId, NotificationTypes.ReservationRejected);
            var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
            fake.FailWith = to => to.Equals(playerEmail, StringComparison.OrdinalIgnoreCase)
                ? new NotificationEmailSendException("falha simulada com " + playerEmail, isPermanent: false)
                : null;

            var before = factory.Logs.Entries.Count;
            await RunJobAsync(factory);
            var entries = factory.Logs.Entries.Skip(before).ToList();

            Assert.Contains(entries, entry => entry.Contains("SendNotificationEmailsJob concluído", StringComparison.Ordinal));

            var sent = Assert.Single(fake.GetAll(scenario.RecipientEmail));
            foreach (var entry in entries)
            {
                Assert.DoesNotContain(scenario.RecipientEmail, entry, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(playerEmail, entry, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(sent.Subject, entry, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            foreach (var email in emails)
            {
                await MatchCreationTests.CleanupAsync(factory, email);
            }
        }
    }

    // ---------------------------------------------------------------------
    // 9. Gatilho de dev e job recorrente.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Dev_run_endpoint_sends_pending_emails_in_development()
    {
        await using var factory = new EmailJobTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-dev");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var id = await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved);

            using (var response = await client.PostAsync(DevRunPath, content: null))
            {
                Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            }

            Assert.Equal(NotificationEmailStatus.Sent, (await ReadByIdAsync(factory, id)).EmailStatus);
            Assert.Single(factory.Services.GetRequiredService<FakeNotificationEmailSender>().GetAll(email));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Dev_run_endpoint_does_not_exist_in_production()
    {
        await using var factory = new VerificationTestFactory("Production", resendApiKey: "re_teste_chave_falsa");
        using var client = factory.CreateClient();

        using var response = await client.PostAsync(DevRunPath, content: null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Recurring_notification_emails_job_is_not_registered_when_hangfire_server_is_off()
    {
        // O storage do Hangfire é o banco de teste compartilhado: registros deixados por outra
        // execução (ex.: E2E com o servidor ligado) não podem decidir este teste. Remove-se antes
        // de subir o host, que tem StartServer=false e não deve recriá-los. Sem fallback para o
        // banco de dev: exige FECHA11_TEST_DB_CONNECTION.
        var storageConnectionString = Environment.GetEnvironmentVariable("FECHA11_TEST_DB_CONNECTION")
            ?? throw new InvalidOperationException("FECHA11_TEST_DB_CONNECTION ausente; o teste não usa o banco de dev por padrão.");
        // Remoção direta no schema do Hangfire.PostgreSql (hash "recurring-job:<id>" e índice
        // "recurring-jobs"): o RecurringJobManager falha aqui com LoggerFactory descartado.
        await using (var cleanup = new NpgsqlConnection(storageConnectionString))
        {
            await cleanup.OpenAsync();
            foreach (var recurringJobId in new[] { "notification-emails", "match-reminders" })
            {
                await using var delete = new NpgsqlCommand(
                    "DELETE FROM hangfire.hash WHERE key = @hashKey; DELETE FROM hangfire.set WHERE key = 'recurring-jobs' AND value = @jobId;",
                    cleanup);
                delete.Parameters.AddWithValue("hashKey", "recurring-job:" + recurringJobId);
                delete.Parameters.AddWithValue("jobId", recurringJobId);
                await delete.ExecuteNonQueryAsync();
            }
        }

        using var factory = new EmailJobTestFactory();
        using var host = factory.CreateClient();

        // Consulta direta no storage (mesmo banco de teste) após o host subir: JobStorage.Current
        // não é inicializado de forma confiável neste teste isolado.
        await using var verify = new NpgsqlConnection(storageConnectionString);
        await verify.OpenAsync();
        await using var registeredCount = new NpgsqlCommand(
            "SELECT count(*) FROM hangfire.set WHERE key = 'recurring-jobs' AND value IN ('notification-emails', 'match-reminders')",
            verify);
        var registered = (long)(await registeredCount.ExecuteScalarAsync())!;

        Assert.Equal(0L, registered);
    }

    // =====================================================================
    // Cenários dos gatilhos reais.
    // =====================================================================

    private sealed record Scenario(
        Guid MatchId,
        Guid OccurrenceId,
        Guid RecipientId,
        string RecipientEmail,
        string SubjectFragment,
        string LinkPath,
        bool ExactLink);

    private static Task<Scenario> TriggerAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string type,
        DateTimeOffset now,
        List<string> emails) => type switch
        {
            NotificationTypes.ReservationRequested => RequestAsync(factory, client, emails, ActorName, MatchName),
            NotificationTypes.ReservationApproved => ReviewAsync(factory, client, emails, "approve", MatchReservationStatus.Pending, "Você tá dentro! Vaga confirmada em Racha Teste"),
            NotificationTypes.ReservationRejected => ReviewAsync(factory, client, emails, "reject", MatchReservationStatus.Pending, "Seu pedido de vaga em Racha Teste não foi aceito"),
            NotificationTypes.ReservationRemoved => ReviewAsync(factory, client, emails, "remove", MatchReservationStatus.Confirmed, "Você foi removido de Racha Teste"),
            NotificationTypes.ReservationCancelledByParticipant => CancelByParticipantAsync(factory, client, emails),
            NotificationTypes.MatchUpdated => MatchUpdatedAsync(factory, client, emails),
            NotificationTypes.MatchCancelled => MatchCancelledAsync(factory, client, emails),
            NotificationTypes.MatchReminder => ReminderAsync(factory, client, now, emails),
            NotificationTypes.WaitlistInvited => WaitlistInvitedAsync(factory, client, emails),
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "tipo sem cenário"),
        };

    /// <summary>Pedido manual: notifica só o organizador, com link para a aba de pedidos.</summary>
    private static async Task<Scenario> RequestAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        List<string> emails,
        string actorName,
        string matchName)
    {
        var orgEmail = UniqueEmail($"{Prefix}-req-org");
        var playerEmail = UniqueEmail($"{Prefix}-req-p");
        emails.Add(orgEmail);
        emails.Add(playerEmail);

        var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, orgEmail);
        var (playerId, playerToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, playerEmail);
        await ReservationTestSupport.SetBirthDateAsync(factory, playerId, WaitlistTestSupport.EligibleBirthDate);
        await SetFullNameAsync(factory, playerId, actorName);
        var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
        await SetMatchNameAsync(factory, fixture.MatchId, matchName);

        using (var response = await ReservationTestSupport.PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken))
        {
            Assert.Equal("Pending", (await ReservationTestSupport.ReadOutcomeAsync(response)).ReservationStatus);
        }

        var clean = string.Join(' ', matchName.Split(['\r', '\n', ' '], StringSplitOptions.RemoveEmptyEntries));
        return new Scenario(
            fixture.MatchId,
            fixture.OccurrenceId,
            orgId,
            orgEmail,
            $"{actorName} pediu vaga em {clean}",
            $"/matches/{fixture.MatchId}?occurrenceId={fixture.OccurrenceId}#pedidos",
            ExactLink: true);
    }

    /// <summary>Aprovação, rejeição ou remoção pelo organizador: notifica o participante.</summary>
    private static async Task<Scenario> ReviewAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        List<string> emails,
        string action,
        MatchReservationStatus initial,
        string subjectFragment)
    {
        var orgEmail = UniqueEmail($"{Prefix}-{action}-org");
        var playerEmail = UniqueEmail($"{Prefix}-{action}-p");
        emails.Add(orgEmail);
        emails.Add(playerEmail);

        var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, orgEmail);
        var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, playerEmail);
        var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
        await SetMatchNameAsync(factory, fixture.MatchId, MatchName);
        var reservationId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, initial);

        using (var response = await ReviewReservationTestSupport.PostReviewAsync(client, action, fixture.MatchId, fixture.OccurrenceId, reservationId, orgToken))
        {
            Assert.True(response.IsSuccessStatusCode, $"ação {action} respondeu {(int)response.StatusCode}");
        }

        return new Scenario(
            fixture.MatchId,
            fixture.OccurrenceId,
            playerId,
            playerEmail,
            subjectFragment,
            $"/matches/{fixture.MatchId}?occurrenceId={fixture.OccurrenceId}",
            ExactLink: true);
    }

    /// <summary>Participante cancela a própria vaga confirmada: notifica o organizador.</summary>
    private static async Task<Scenario> CancelByParticipantAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        List<string> emails)
    {
        var orgEmail = UniqueEmail($"{Prefix}-pcan-org");
        var playerEmail = UniqueEmail($"{Prefix}-pcan-p");
        emails.Add(orgEmail);
        emails.Add(playerEmail);

        var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, orgEmail);
        var (playerId, playerToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, playerEmail);
        await SetFullNameAsync(factory, playerId, ActorName);
        var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);
        await SetMatchNameAsync(factory, fixture.MatchId, MatchName);
        var reservationId = await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);
        var cancelPath = ReservationTestSupport.ReservationsPath(fixture.MatchId, fixture.OccurrenceId) + $"/{reservationId}/cancel";

        using (var response = await PostAsync(client, cancelPath, playerToken))
        {
            Assert.True(response.IsSuccessStatusCode, $"cancelamento respondeu {(int)response.StatusCode}");
        }

        return new Scenario(
            fixture.MatchId,
            fixture.OccurrenceId,
            orgId,
            orgEmail,
            $"{ActorName} cancelou a vaga em {MatchName}",
            $"/matches/{fixture.MatchId}?occurrenceId={fixture.OccurrenceId}",
            ExactLink: true);
    }

    /// <summary>Edição de descrição com um confirmado: notifica o confirmado.</summary>
    private static async Task<Scenario> MatchUpdatedAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        List<string> emails)
    {
        var orgEmail = UniqueEmail($"{Prefix}-upd-org");
        var thirdEmail = UniqueEmail($"{Prefix}-upd-t");
        emails.Add(orgEmail);
        emails.Add(thirdEmail);

        var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, orgEmail);
        var (thirdId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, thirdEmail);
        var (matchId, occurrenceId) = await CreateMatchAsync(factory, client, orgToken);
        await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, thirdId, MatchReservationStatus.Confirmed);

        var body = MatchCreationTests.ValidBody();
        body["description"] = "Descrição nova da partida";
        using (var response = await SendJsonAsync(client, HttpMethod.Patch, $"{MatchesPath}/{matchId}", body, orgToken))
        {
            Assert.True(response.IsSuccessStatusCode, $"edição respondeu {(int)response.StatusCode}");
        }

        // Nome de exibição trocado no banco depois da edição (o e-mail é renderizado no envio).
        await SetMatchNameAsync(factory, matchId, MatchName);

        return new Scenario(matchId, occurrenceId, thirdId, thirdEmail, "A partida Racha Teste foi atualizada", string.Empty, ExactLink: false);
    }

    /// <summary>Cancelamento da partida com um confirmado: notifica o confirmado.</summary>
    private static async Task<Scenario> MatchCancelledAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        List<string> emails)
    {
        var orgEmail = UniqueEmail($"{Prefix}-mcan-org");
        var confirmedEmail = UniqueEmail($"{Prefix}-mcan-c");
        emails.Add(orgEmail);
        emails.Add(confirmedEmail);

        var (_, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, orgEmail);
        var (confirmedId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, confirmedEmail);
        var (matchId, occurrenceId) = await CreateMatchAsync(factory, client, orgToken);
        await SetMatchNameAsync(factory, matchId, MatchName);
        await ReviewReservationTestSupport.AddReviewReservationAsync(factory, occurrenceId, confirmedId, MatchReservationStatus.Confirmed);

        using (var response = await SendJsonAsync(client, HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel", null, orgToken))
        {
            Assert.True(response.IsSuccessStatusCode, $"cancelamento respondeu {(int)response.StatusCode}");
        }

        return new Scenario(matchId, occurrenceId, confirmedId, confirmedEmail, "A partida Racha Teste foi cancelada", string.Empty, ExactLink: false);
    }

    /// <summary>Lembrete gerado pelo job de lembretes (relógio fixo, 2 h antes da ocorrência).</summary>
    private static async Task<Scenario> ReminderAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        DateTimeOffset now,
        List<string> emails)
    {
        var orgEmail = UniqueEmail($"{Prefix}-rem-org");
        var playerEmail = UniqueEmail($"{Prefix}-rem-p");
        emails.Add(orgEmail);
        emails.Add(playerEmail);

        var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, orgEmail);
        var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, playerEmail);
        var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now.AddHours(2));
        await SetMatchNameAsync(factory, fixture.MatchId, MatchName);
        await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

        using (var scope = factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<SendMatchRemindersJob>().ExecuteAsync(CancellationToken.None);
        }

        return new Scenario(
            fixture.MatchId,
            fixture.OccurrenceId,
            playerId,
            playerEmail,
            "Racha Teste começa em breve",
            $"/matches/{fixture.MatchId}?occurrenceId={fixture.OccurrenceId}",
            ExactLink: true);
    }

    /// <summary>Convite da lista de espera após a abertura de vaga: notifica o convidado.</summary>
    private static async Task<Scenario> WaitlistInvitedAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        List<string> emails)
    {
        var orgEmail = UniqueEmail($"{Prefix}-wl-org");
        var playerEmail = UniqueEmail($"{Prefix}-wl-p");
        emails.Add(orgEmail);
        emails.Add(playerEmail);

        var (orgId, orgToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, orgEmail);
        var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, playerEmail);
        await ReservationTestSupport.SetBirthDateAsync(factory, playerId, WaitlistTestSupport.EligibleBirthDate);
        var fixture = await WaitlistTestSupport.FullAsync(factory, orgId, MatchApprovalMode.Manual);
        await SetMatchNameAsync(factory, fixture.MatchId, MatchName);
        var waitlistedId = await WaitlistTestSupport.AddWaitlistedAsync(factory, fixture.OccurrenceId, playerId);
        await ReviewReservationTestSupport.CancelOrganizerSeatAsync(factory, fixture.OccurrenceId, orgId);

        using (var response = await WaitlistTestSupport.InviteAsync(client, fixture.MatchId, fixture.OccurrenceId, waitlistedId, orgToken))
        {
            Assert.True(response.IsSuccessStatusCode, $"convite respondeu {(int)response.StatusCode}");
        }

        return new Scenario(
            fixture.MatchId,
            fixture.OccurrenceId,
            playerId,
            playerEmail,
            "Abriu vaga em Racha Teste: você foi convidado",
            $"/matches/{fixture.MatchId}?occurrenceId={fixture.OccurrenceId}",
            ExactLink: true);
    }

    // =====================================================================
    // Asserções de conteúdo.
    // =====================================================================

    private static void AssertSpecificEmail(SentNotificationEmail sent, Scenario scenario, string baseUrl)
    {
        Assert.Contains(scenario.SubjectFragment, sent.Subject, StringComparison.Ordinal);
        AssertSingleLineSubject(sent.Subject);
        Assert.DoesNotContain("notificação", sent.Subject, StringComparison.OrdinalIgnoreCase);

        // Link absoluto, com a base do front, sem redirect e sem href relativo.
        var expectedHref = scenario.ExactLink
            ? $"href=\"{baseUrl}{scenario.LinkPath}\""
            : $"href=\"{baseUrl}/matches/{scenario.MatchId}";
        Assert.Contains(expectedHref, sent.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotContain("href=\"/", sent.HtmlBody, StringComparison.Ordinal);

        var expectedText = scenario.ExactLink
            ? baseUrl + scenario.LinkPath
            : baseUrl + "/matches/" + scenario.MatchId;
        Assert.Contains(expectedText, sent.TextBody, StringComparison.Ordinal);

        Assert.Contains(Footer, sent.TextBody, StringComparison.Ordinal);
        AssertNoOptOut(sent.HtmlBody + sent.TextBody);
    }

    private static void AssertSingleLineSubject(string subject)
    {
        Assert.DoesNotContain("\r", subject, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", subject, StringComparison.Ordinal);
        Assert.True(subject.Length <= 150, $"assunto com {subject.Length} caracteres");
    }

    private static void AssertNoOptOut(string content)
    {
        foreach (var term in new[] { "descadastr", "unsubscribe", "cancelar notifica", "preferências de e-mail", "optout", "opt-out" })
        {
            Assert.False(content.Contains(term, StringComparison.OrdinalIgnoreCase), $"termo de opt-out encontrado: {term}");
        }
    }

    // =====================================================================
    // Auxiliares de banco e de host.
    // =====================================================================

    private static async Task RunJobWithTokenAsync(WebApplicationFactory<Program> factory, CancellationToken cancellationToken)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SendNotificationEmailsJob>().ExecuteAsync(cancellationToken);
    }

    /// <summary>Pendentes do mesmo usuário com CreatedAt crescente (ordem em que o job reivindica).</summary>
    private static async Task InsertBatchAsync(WebApplicationFactory<Program> factory, Guid userId, int count)
    {
        var now = DateTimeOffset.UtcNow;
        for (var index = 0; index < count; index++)
        {
            await InsertRowAsync(factory, userId, NotificationTypes.ReservationApproved, createdAt: now.AddMinutes(-10 + index));
        }
    }

    private static List<Notification> OrderedByCreation(IEnumerable<Notification> rows) =>
        rows.OrderBy(row => row.CreatedAt).ThenBy(row => row.Id).ToList();

    private static async Task SetClaimedAtAsync(WebApplicationFactory<Program> factory, Guid id, DateTimeOffset when)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<Notification>()
            .Where(n => n.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(n => n.EmailClaimedAt, when));
    }

    /// <summary>Lookup de destinatários que cancela o token antes de responder (cancelamento na preparação do lote).</summary>
    private sealed class CancellingEmailLookup(CancellationTokenSource cts) : IUserEmailLookup
    {
        public Task<IReadOnlyDictionary<Guid, string?>> GetDeliverableEmailsAsync(
            IReadOnlyCollection<Guid> userIds,
            CancellationToken cancellationToken)
        {
            cts.Cancel();
            throw new OperationCanceledException(cancellationToken);
        }
    }

    private static async Task RunJobAsync(WebApplicationFactory<Program> factory)
    {
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<SendNotificationEmailsJob>().ExecuteAsync(CancellationToken.None);
    }

    private static async Task<Guid> InsertRowAsync(
        WebApplicationFactory<Program> factory,
        Guid userId,
        string type,
        NotificationEmailStatus status = NotificationEmailStatus.Pending,
        IReadOnlyDictionary<string, string>? payload = null,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? claimedAt = null)
    {
        var id = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Notification>().Add(new Notification
        {
            Id = id,
            UserId = userId,
            Type = type,
            PayloadJson = JsonSerializer.Serialize(payload ?? new Dictionary<string, string>()),
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow,
            EmailStatus = status,
            EmailClaimedAt = claimedAt,
        });
        await db.SaveChangesAsync();
        return id;
    }

    /// <summary>Linha legada: INSERT sem as colunas de e-mail (fica <c>None</c>).</summary>
    private static async Task<Guid> InsertLegacyRowAsync(WebApplicationFactory<Program> factory, Guid userId, string type)
    {
        var id = Guid.NewGuid();
        const string payloadJson = "{}";
        var createdAt = DateTimeOffset.UtcNow;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "Notifications" ("Id", "UserId", "Type", "PayloadJson", "DedupeKey", "ReadAt", "CreatedAt")
            VALUES ({id}, {userId}, {type}, {payloadJson}::jsonb, NULL, NULL, {createdAt})
            """);
        return id;
    }

    private static async Task<List<Notification>> ReadEntitiesAsync(WebApplicationFactory<Program> factory, Guid userId, string type)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Notification>()
            .AsNoTracking()
            .Where(n => n.UserId == userId && n.Type == type)
            .ToListAsync();
    }

    private static async Task<List<Notification>> ReadAllForUserAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Notification>()
            .AsNoTracking()
            .Where(n => n.UserId == userId)
            .ToListAsync();
    }

    private static async Task<Notification> ReadByIdAsync(WebApplicationFactory<Program> factory, Guid id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Notification>().AsNoTracking().SingleAsync(n => n.Id == id);
    }

    private static async Task SetNextAttemptAsync(WebApplicationFactory<Program> factory, Guid id, DateTimeOffset when)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<Notification>()
            .Where(n => n.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(n => n.EmailNextAttemptAt, when));
    }

    private static async Task SetFullNameAsync(WebApplicationFactory<Program> factory, Guid userId, string fullName) =>
        await NotificationTestSupport.SetFullNameAsync(factory, userId, fullName);

    private static async Task SetMatchNameAsync(WebApplicationFactory<Program> factory, Guid matchId, string name) =>
        await NotificationTestSupport.SetMatchNameAsync(factory, matchId, name);

    private static async Task<(Guid MatchId, Guid OccurrenceId)> CreateMatchAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string token)
    {
        using var response = await MatchCreationTests.PostMatchAsync(client, MatchCreationTests.ValidBody(), token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var matchId = json.RootElement.GetProperty("id").GetGuid();
        return (matchId, await FirstOccurrenceIdAsync(factory, matchId));
    }

    private static Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        object? body,
        string token)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }
}

/// <summary>
/// Host de Development para os testes do job de e-mail: lote configurável
/// (<c>Notifications:EmailBatchSize</c>, alto por padrão para não depender de
/// linhas deixadas por outros testes), relógio opcional, publicador defeituoso
/// opcional e captura de logs em <see cref="Logs"/>. Hangfire sem servidor.
/// </summary>
public sealed class EmailJobTestFactory(
    TimeProvider? timeProvider = null,
    bool faultyPublisher = false,
    int batchSize = 500,
    IUserEmailLookup? userEmailLookup = null) : WebApplicationFactory<Program>
{
    public CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        builder.UseSetting("Notifications:EmailBatchSize", batchSize.ToString(System.Globalization.CultureInfo.InvariantCulture));

        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(LogLevel.Information);
            logging.AddProvider(Logs);
        });

        builder.ConfigureTestServices(services =>
        {
            if (timeProvider is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(timeProvider);
            }

            if (userEmailLookup is not null)
            {
                services.RemoveAll<IUserEmailLookup>();
                services.AddSingleton(userEmailLookup);
            }

            if (faultyPublisher)
            {
                services.RemoveAll<INotificationPublisher>();
                services.AddScoped<INotificationPublisher, FaultyNotificationPublisher>();
            }
        });
    }
}
