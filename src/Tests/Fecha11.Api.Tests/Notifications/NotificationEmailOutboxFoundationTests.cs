using System.Net;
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
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Notifications.NotificationTestSupport;

namespace Fecha11.Api.Tests.Notifications;

/// <summary>
/// Fundação do canal de e-mail (spec 0019, fatia 1): estado de outbox
/// (<c>EmailStatus</c>/<c>EmailAttempts</c>) gravado pelo publisher e pelo job
/// de lembrete; linhas legadas em <c>None</c>; contrato <see cref="IUserEmailLookup"/>;
/// DI do sender (fake em Development, Resend fora dele); endpoint de dev do
/// último e-mail; fake sender; e fail-closed de <c>FRONTEND_URL</c>.
/// </summary>
public sealed class NotificationEmailOutboxFoundationTests
{
    private const string Prefix = "not-eml";

    // ---------------------------------------------------------------------
    // 1. Publisher grava Pending (gatilho real: pedido de reserva manual).
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Publisher_writes_email_status_pending_and_zero_attempts()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-pub-org");
        var emailPlayer = UniqueEmail($"{Prefix}-pub-p");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, playerToken) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            await ReservationTestSupport.SetBirthDateAsync(factory, playerId, WaitlistTestSupport.EligibleBirthDate);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 5, approvalMode: MatchApprovalMode.Manual);

            using (var response = await ReservationTestSupport.PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken))
            {
                Assert.Equal("Pending", (await ReservationTestSupport.ReadOutcomeAsync(response)).ReservationStatus);
            }

            var row = Assert.Single(await ReadEntitiesAsync(factory, orgId, NotificationTypes.ReservationRequested));
            Assert.Equal(NotificationEmailStatus.Pending, row.EmailStatus);
            Assert.Equal((short)0, row.EmailAttempts);
            Assert.Null(row.EmailSentAt);
            Assert.Null(row.EmailClaimedAt);
            Assert.Null(row.EmailNextAttemptAt);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    // ---------------------------------------------------------------------
    // 2. SendMatchRemindersJob grava Pending (1) nas linhas que insere.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Match_reminder_job_writes_email_status_pending()
    {
        var now = DateTimeOffset.UtcNow;
        await using var factory = new NotificationTestFactory(new MatchCreationTests.FixedTimeProvider(now));
        using var client = factory.CreateClient();
        var emailOrg = UniqueEmail($"{Prefix}-job-org");
        var emailPlayer = UniqueEmail($"{Prefix}-job-p");

        try
        {
            var (orgId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailOrg);
            var (playerId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailPlayer);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, orgId, totalCapacity: 10, startsAt: now.AddHours(2));
            await ReviewReservationTestSupport.AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            using (var scope = factory.Services.CreateScope())
            {
                var job = scope.ServiceProvider.GetRequiredService<SendMatchRemindersJob>();
                await job.ExecuteAsync(CancellationToken.None);
            }

            foreach (var userId in new[] { orgId, playerId })
            {
                var row = Assert.Single(await ReadEntitiesAsync(factory, userId, NotificationTypes.MatchReminder));
                Assert.Equal(NotificationEmailStatus.Pending, row.EmailStatus);
                Assert.Equal((short)0, row.EmailAttempts);
                Assert.Equal((short)1, (short)row.EmailStatus);
            }
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailOrg);
            await MatchCreationTests.CleanupAsync(factory, emailPlayer);
        }
    }

    // ---------------------------------------------------------------------
    // 3. Linha legada (SQL cru sem EmailStatus) fica None (0), nunca Pending.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Legacy_row_inserted_without_email_status_defaults_to_none()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{Prefix}-legacy");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var id = Guid.NewGuid();

            const string payloadJson = "{}";
            var type = NotificationTypes.ReservationApproved;
            var createdAt = DateTimeOffset.UtcNow;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"""
                    INSERT INTO "Notifications" ("Id", "UserId", "Type", "PayloadJson", "DedupeKey", "ReadAt", "CreatedAt")
                    VALUES ({id}, {userId}, {type}, {payloadJson}::jsonb, NULL, NULL, {createdAt})
                    """);
            }

            var row = Assert.Single(await ReadEntitiesAsync(factory, userId, NotificationTypes.ReservationApproved));
            Assert.Equal(id, row.Id);
            Assert.Equal(NotificationEmailStatus.None, row.EmailStatus);
            Assert.Equal((short)0, row.EmailAttempts);
            Assert.Null(row.EmailSentAt);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // 4. IUserEmailLookup: confirmado → endereço; não confirmado → null;
    //    id inexistente → null; uma entrada por id informado.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task User_email_lookup_returns_address_only_for_confirmed_users()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailConfirmed = UniqueEmail($"{Prefix}-lookup-ok");
        var emailUnconfirmed = UniqueEmail($"{Prefix}-lookup-pend");

        try
        {
            var (confirmedId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailConfirmed);
            var unconfirmedId = await MatchCreationTests.RegisterAsync(client, emailUnconfirmed);
            var unknownId = Guid.NewGuid();

            using var scope = factory.Services.CreateScope();
            var lookup = scope.ServiceProvider.GetRequiredService<IUserEmailLookup>();

            var result = await lookup.GetDeliverableEmailsAsync(
                [confirmedId, unconfirmedId, unknownId, confirmedId],
                CancellationToken.None);

            Assert.Equal(3, result.Count);
            Assert.Equal(emailConfirmed, result[confirmedId]);
            Assert.True(result.ContainsKey(unconfirmedId));
            Assert.Null(result[unconfirmedId]);
            Assert.True(result.ContainsKey(unknownId));
            Assert.Null(result[unknownId]);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailConfirmed);
            await MatchCreationTests.CleanupAsync(factory, emailUnconfirmed);
        }
    }

    // ---------------------------------------------------------------------
    // 5. DI e endpoint de dev.
    // ---------------------------------------------------------------------

    [Fact]
    public void Development_resolves_fake_notification_sender_and_options()
    {
        using var factory = new NotificationTestFactory();
        using var scope = factory.Services.CreateScope();

        var sender = scope.ServiceProvider.GetRequiredService<INotificationEmailSender>();
        var fake = scope.ServiceProvider.GetRequiredService<FakeNotificationEmailSender>();
        var options = scope.ServiceProvider.GetRequiredService<NotificationEmailOptions>();

        Assert.IsType<FakeNotificationEmailSender>(sender);
        Assert.Same(fake, sender);
        Assert.True(Uri.TryCreate(options.FrontendBaseUrl, UriKind.Absolute, out _));
        Assert.False(options.FrontendBaseUrl.EndsWith('/'));
    }

    [Fact]
    public async Task Dev_last_notification_email_route_exists_in_development()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        const string to = "dev-route.destinatario@exemplo.com";

        // Antes de qualquer envio a rota existe e responde 404 (nada capturado).
        using (var empty = await client.GetAsync($"/api/v1/dev/last-notification-email?to={to}"))
        {
            Assert.Equal(HttpStatusCode.NotFound, empty.StatusCode);
        }

        // Depois de um envio pelo fake, a mesma rota responde 200 com o e-mail.
        var fake = factory.Services.GetRequiredService<FakeNotificationEmailSender>();
        await fake.SendAsync(to, "Assunto de teste", "<p>html</p>", "texto", CancellationToken.None);

        using var response = await client.GetAsync($"/api/v1/dev/last-notification-email?to={to}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
        Assert.Equal("Assunto de teste", body!.RootElement.GetProperty("subject").GetString());
        Assert.Equal("texto", body.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Dev_last_notification_email_route_is_not_mapped_outside_development()
    {
        await using var factory = new VerificationTestFactory("Production", resendApiKey: "re_teste_chave_falsa");
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/v1/dev/last-notification-email?to=alguem@exemplo.com");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(factory.Services.GetService<FakeNotificationEmailSender>());
        Assert.IsType<ResendNotificationEmailSender>(
            factory.Services.GetRequiredService<INotificationEmailSender>());
    }

    // ---------------------------------------------------------------------
    // 6. Fake sender: guarda por destinatário normalizado; FailWith lança.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Fake_sender_stores_by_normalized_recipient_in_send_order()
    {
        var fake = new FakeNotificationEmailSender();

        await fake.SendAsync("Ana@Exemplo.com", "primeiro", "h1", "t1", CancellationToken.None);
        await fake.SendAsync("ana@exemplo.com", "segundo", "h2", "t2", CancellationToken.None);

        Assert.True(fake.TryGetLast("  ANA@exemplo.COM ", out var last));
        Assert.Equal("segundo", last.Subject);
        Assert.Equal("t2", last.TextBody);

        var all = fake.GetAll("ana@EXEMPLO.com");
        Assert.Equal(new[] { "primeiro", "segundo" }, all.Select(e => e.Subject));

        Assert.False(fake.TryGetLast("outra@exemplo.com", out _));
        Assert.Empty(fake.GetAll("outra@exemplo.com"));
    }

    [Fact]
    public async Task Fake_sender_failwith_throws_and_captures_nothing_for_that_recipient()
    {
        var fake = new FakeNotificationEmailSender
        {
            FailWith = to => to.StartsWith("falha@", StringComparison.OrdinalIgnoreCase)
                ? new NotificationEmailSendException("falha simulada", isPermanent: false)
                : null,
        };

        var thrown = await Assert.ThrowsAsync<NotificationEmailSendException>(
            async () => await fake.SendAsync("Falha@exemplo.com", "s", "h", "t", CancellationToken.None));
        Assert.False(thrown.IsPermanent);

        Assert.Empty(fake.GetAll("falha@exemplo.com"));
        Assert.False(fake.TryGetLast("falha@exemplo.com", out _));

        // Destinatário que não casa com a condição segue normal.
        await fake.SendAsync("ok@exemplo.com", "s-ok", "h", "t", CancellationToken.None);
        Assert.Equal("s-ok", fake.GetAll("ok@exemplo.com").Single().Subject);
    }

    // ---------------------------------------------------------------------
    // 7. Fail-closed de FRONTEND_URL fora de Development (ordem: depois de
    //    JWT, Google e RESEND, que este teste configura corretamente).
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData("", "ausente")]
    [InlineData("http://fecha11.test", "não-https")]
    [InlineData("https://fecha11.test/", "barra final")]
    [InlineData("fecha11.test", "sem esquema absoluto")]
    public async Task Host_fails_to_start_outside_development_with_invalid_frontend_url(string frontendUrl, string reason)
    {
        await using var factory = new FrontendUrlTestFactory("Production", frontendUrl);

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => Task.Run(() => factory.CreateClient()));

        Assert.Contains("FRONTEND_URL", exception.ToString());
        Assert.NotEmpty(reason);
    }

    [Fact]
    public async Task Host_starts_outside_development_with_valid_https_frontend_url()
    {
        await using var factory = new FrontendUrlTestFactory("Production", "https://fecha11.test");
        using var client = factory.CreateClient();

        var options = factory.Services.GetRequiredService<NotificationEmailOptions>();

        Assert.Equal("https://fecha11.test", options.FrontendBaseUrl);
        Assert.IsType<ResendNotificationEmailSender>(factory.Services.GetRequiredService<INotificationEmailSender>());
    }

    // ---------------------------------------------------------------------
    // O2 (spec 0019, correção): query e fragmento são recusados fora de Development.
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData("https://fecha11.test?a=b")]
    [InlineData("https://fecha11.test#f")]
    public async Task Host_fails_to_start_outside_development_with_query_or_fragment_in_frontend_url(string frontendUrl)
    {
        await using var factory = new FrontendUrlTestFactory("Production", frontendUrl);

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => Task.Run(() => factory.CreateClient()));

        Assert.Contains("FRONTEND_URL", exception.ToString());
    }

    /// <summary>
    /// Caracterização do código atual: caminho em FRONTEND_URL não é recusado.
    /// INFRASTRUCTURE.md não menciona caminho (nem permite nem proíbe), então o
    /// teste fixa o comportamento do código, não uma regra documentada.
    /// </summary>
    [Fact]
    public async Task Host_starts_outside_development_with_https_path_in_frontend_url_as_currently_coded()
    {
        await using var factory = new FrontendUrlTestFactory("Production", "https://fecha11.test/caminho");
        using var client = factory.CreateClient();

        var options = factory.Services.GetRequiredService<NotificationEmailOptions>();

        Assert.Equal("https://fecha11.test/caminho", options.FrontendBaseUrl);
    }

    // ---------------------------------------------------------------------
    // Auxiliares.
    // ---------------------------------------------------------------------

    /// <summary>Linhas de notificação como entidade (sem tracking), incluindo as colunas de e-mail.</summary>
    private static async Task<List<Notification>> ReadEntitiesAsync(
        WebApplicationFactory<Program> factory,
        Guid userId,
        string type)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Notification>()
            .AsNoTracking()
            .Where(n => n.UserId == userId && n.Type == type)
            .ToListAsync();
    }
}

/// <summary>
/// Host em ambiente configurável com <c>FRONTEND_URL</c> controlada pelo teste.
/// <c>""</c> equivale a ausente para o host (<c>IsNullOrWhiteSpace</c>) e
/// sobrescreve qualquer variável de ambiente da máquina. <c>RESEND_API_KEY</c>
/// e <c>JWT_SIGNING_KEY</c>/<c>GOOGLE_MAPS_API_KEY</c> são válidas para que a
/// falha, quando ocorrer, seja só a de <c>FRONTEND_URL</c>.
/// </summary>
internal sealed class FrontendUrlTestFactory(string environment, string frontendUrl) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        builder.UseSetting("RESEND_API_KEY", "re_teste_chave_falsa");
        builder.UseSetting("FRONTEND_URL", frontendUrl);
        UseDefaultSupabaseSettings(builder);
        UseDefaultVapidSettings(builder);
    }
}
