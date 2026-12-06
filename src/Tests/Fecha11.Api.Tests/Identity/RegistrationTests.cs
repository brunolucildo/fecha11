using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Users.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Api.Tests.Identity;

/// <summary>
/// Fatia 1 da spec 0002 (`.plans/0002-user-registration-email-verification-plan.md`):
/// <c>POST /api/v1/auth/register</c> contra Postgres real (sem mock de EF Core).
/// Cobre R1, R2, R3 e R8 (`.specs/0002-user-registration-email-verification.md`).
/// </summary>
public sealed class RegistrationTests
{
    private const string ValidPasswordPrefix = "Senha-Forte#2026-";

    private static string UniqueEmail(string prefix = "tester") =>
        $"{prefix}.{Guid.NewGuid():N}@exemplo.com";

    private static object Payload(string fullName, string email, string password, string? passwordConfirmation = null) =>
        new
        {
            fullName,
            email,
            password,
            passwordConfirmation = passwordConfirmation ?? password,
        };

    private static JsonElement Root(JsonElement element) => element;

    private static string? FindErrorMessage(JsonElement problem, string key)
    {
        if (!problem.TryGetProperty("errors", out var errors))
        {
            return null;
        }

        foreach (var property in errors.EnumerateObject())
        {
            if (string.Equals(property.Name, key, StringComparison.OrdinalIgnoreCase))
            {
                return property.Value[0].GetString();
            }
        }

        return null;
    }

    // ---------------------------------------------------------------------
    // Caso 1 — R1: cadastro válido → 201, corpo mínimo, usuário + perfil no banco.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Register_with_valid_data_returns_201_and_persists_user_and_profile_with_same_id()
    {
        await using var factory = new CapturingRegistrationFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail();
        const string fullName = "Maria da Silva Teste";

        try
        {
            var response = await client.PostAsJsonAsync(
                "/api/v1/auth/register",
                Payload(fullName, email, ValidPasswordPrefix + "A1"));

            Assert.Equal(HttpStatusCode.Created, response.StatusCode);

            using var body = await response.Content.ReadFromJsonAsync<JsonDocument>();
            Assert.NotNull(body);
            var root = body!.RootElement;

            // Corpo mínimo: exatamente { id, email } — sem EmailConfirmed nem outro campo.
            var propertyNames = root.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray();
            Assert.Equal(new[] { "email", "id" }, propertyNames);
            Assert.True(Guid.TryParse(root.GetProperty("id").GetString(), out var userId));
            Assert.Equal(email, root.GetProperty("email").GetString());

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId);
            Assert.NotNull(user);
            Assert.Equal(email, user!.Email);
            Assert.Equal(email.ToUpperInvariant(), user.NormalizedUserName);
            Assert.False(user.EmailConfirmed);

            var profile = await db.Set<UserProfile>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == userId);
            Assert.NotNull(profile);
            Assert.Equal(fullName, profile!.FullName);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 2 — R2: e-mail duplicado (inclusive variando maiúsculas) → 409 genérico.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Register_with_already_registered_email_ignoring_case_returns_generic_409()
    {
        await using var factory = new CapturingRegistrationFactory();
        using var client = factory.CreateClient();
        var baseEmail = UniqueEmail("caso");
        var mixedCaseEmail = baseEmail.ToUpperInvariant().Replace("EXEMPLO.COM", "Exemplo.com");
        var lowerCaseEmail = baseEmail.ToLowerInvariant();

        try
        {
            var first = await client.PostAsJsonAsync(
                "/api/v1/auth/register",
                Payload("Primeiro Cadastro", mixedCaseEmail, ValidPasswordPrefix + "A1"));
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);

            var second = await client.PostAsJsonAsync(
                "/api/v1/auth/register",
                Payload("Segundo Cadastro", lowerCaseEmail, ValidPasswordPrefix + "B2"));

            Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
            Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);

            var raw = await second.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(raw);
            var problem = doc.RootElement;

            Assert.Equal(409, problem.GetProperty("status").GetInt32());
            Assert.Equal("https://fecha11.app/errors/email-already-registered", problem.GetProperty("type").GetString());

            // R2: não pode revelar qual dado colidiu nem nada da conta existente.
            Assert.DoesNotContain("username", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("nome de usuário", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(baseEmail, raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("EmailConfirmed", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("CreatedAt", raw, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, baseEmail, mixedCaseEmail, lowerCaseEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 3 — R3: senha fraca → 400 ValidationProblemDetails com mensagens PT-BR.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Register_with_weak_password_returns_400_with_pt_br_messages()
    {
        await using var factory = new CapturingRegistrationFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("fraca");

        try
        {
            var response = await client.PostAsJsonAsync(
                "/api/v1/auth/register",
                Payload("Senha Fraca", email, "123"));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

            var raw = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(raw);
            var problem = doc.RootElement;

            Assert.True(problem.TryGetProperty("errors", out _), "Esperado ValidationProblemDetails com 'errors'.");

            // Mensagem exata em PT-BR do ErrorDescriberPtBr (não o default em inglês do Identity).
            Assert.Equal(
                "A senha precisa ter no mínimo 8 caracteres.",
                FindErrorMessage(problem, "PasswordTooShort"));

            // Nenhuma mensagem do Identity em inglês deve vazar.
            foreach (var property in problem.GetProperty("errors").EnumerateObject())
            {
                foreach (var message in property.Value.EnumerateArray())
                {
                    var text = message.GetString() ?? string.Empty;
                    Assert.DoesNotContain("Passwords must", text, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("must be at least", text, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("must have", text, StringComparison.OrdinalIgnoreCase);
                }
            }

            // Nenhum usuário pode ter sido criado.
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            Assert.False(await db.Users.AnyAsync(u => u.NormalizedUserName == email.ToUpperInvariant()));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 4 — confirmação de senha divergente → 400 antes de qualquer CreateAsync.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Register_with_mismatched_password_confirmation_returns_400_and_creates_nothing()
    {
        await using var factory = new CapturingRegistrationFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail("divergente");

        try
        {
            var response = await client.PostAsJsonAsync(
                "/api/v1/auth/register",
                Payload("Confirmacao Divergente", email, ValidPasswordPrefix + "A1", ValidPasswordPrefix + "A2"));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

            var raw = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(raw);
            Assert.NotNull(FindErrorMessage(doc.RootElement, "PasswordConfirmation"));

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            Assert.False(await db.Users.AnyAsync(u => u.NormalizedUserName == email.ToUpperInvariant()));
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 5 — R8: a senha em texto puro nunca aparece em nenhuma linha de log,
    // no caminho de sucesso nem no de falha. Antes, prova-se que a captura
    // realmente recebeu logs (senão o teste passaria vazio).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Password_never_appears_in_any_log_line_on_success_or_failure()
    {
        await using var factory = new CapturingRegistrationFactory();
        using var client = factory.CreateClient();
        var successEmail = UniqueEmail("log-ok");
        var failureEmail = UniqueEmail("log-falha");
        var successPassword = ValidPasswordPrefix + Guid.NewGuid().ToString("N");
        var failurePassword = "Fraca-" + Guid.NewGuid().ToString("N")[..10];

        try
        {
            var success = await client.PostAsJsonAsync(
                "/api/v1/auth/register",
                Payload("Log Sucesso", successEmail, successPassword));
            Assert.Equal(HttpStatusCode.Created, success.StatusCode);

            // Falha por política de senha (senha curta/sem maiúscula) com a mesma senha no log.
            var failure = await client.PostAsJsonAsync(
                "/api/v1/auth/register",
                Payload("Log Falha", failureEmail, failurePassword, failurePassword + "x"));
            Assert.Equal(HttpStatusCode.BadRequest, failure.StatusCode);

            var logs = factory.Logs.Entries;

            // Sanidade: a captura de fato recebeu logs da aplicação (inclui o INFO de sucesso).
            Assert.NotEmpty(logs);
            Assert.Contains(logs, line => line.Contains("cadastrado", StringComparison.OrdinalIgnoreCase));

            foreach (var line in logs)
            {
                Assert.DoesNotContain(successPassword, line, StringComparison.Ordinal);
                Assert.DoesNotContain(failurePassword, line, StringComparison.Ordinal);
            }
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, successEmail, failureEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 6 — índice único do banco é a rede de segurança (não só o CreateAsync).
    // Determinístico: insere direto pelo EF, sem passar pela checagem do UserManager.
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Database_unique_index_rejects_second_user_with_same_normalized_username()
    {
        await using var factory = new CapturingRegistrationFactory();
        // Garante que o host (e as migrations) subiu antes de usar o banco.
        using var client = factory.CreateClient();
        var email = UniqueEmail("indice");
        var normalized = email.ToUpperInvariant();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        try
        {
            db.Users.Add(new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = email,
                NormalizedUserName = normalized,
                Email = email,
                NormalizedEmail = normalized,
                SecurityStamp = Guid.NewGuid().ToString("N"),
            });
            await db.SaveChangesAsync();

            db.ChangeTracker.Clear();
            db.Users.Add(new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = email,
                NormalizedUserName = normalized,
                Email = email,
                NormalizedEmail = normalized,
                SecurityStamp = Guid.NewGuid().ToString("N"),
            });

            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        finally
        {
            db.ChangeTracker.Clear();
            await RegistrationTestCleanup.DeleteUsersAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Caso 7 — corrida: duas requisições simultâneas com o mesmo e-mail.
    // Exatamente uma 201 e uma 409 (nunca 500, nunca duas 201).
    // ---------------------------------------------------------------------
    [Fact]
    public async Task Concurrent_registrations_with_same_email_yield_exactly_one_201_and_one_409()
    {
        await using var factory = new CapturingRegistrationFactory();
        using var clientA = factory.CreateClient();
        using var clientB = factory.CreateClient();

        // 2 rodadas (4 requisições) e não 5: o rate limit por IP da Fatia 2 (5/min,
        // ver Program.cs) bloquearia a 6ª requisição do mesmo IP de teste.
        const int rounds = 2;
        var emails = Enumerable.Range(0, rounds).Select(i => UniqueEmail($"corrida{i}")).ToArray();

        try
        {
            var outcomes = new List<(string Email, HttpStatusCode[] Statuses)>();

            foreach (var email in emails)
            {
                var variantEmail = email.ToUpperInvariant();
                var tasks = new[]
                {
                    clientA.PostAsJsonAsync("/api/v1/auth/register", Payload("Corrida A", email, ValidPasswordPrefix + "A1")),
                    clientB.PostAsJsonAsync("/api/v1/auth/register", Payload("Corrida B", variantEmail, ValidPasswordPrefix + "B2")),
                };

                var responses = await Task.WhenAll(tasks);
                outcomes.Add((email, responses.Select(r => r.StatusCode).OrderBy(s => (int)s).ToArray()));
            }

            foreach (var (email, statuses) in outcomes)
            {
                Assert.True(
                    statuses.SequenceEqual(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }),
                    $"Corrida para {email}: esperado [201, 409], obtido [{string.Join(", ", statuses.Select(s => (int)s))}].");
            }
        }
        finally
        {
            await RegistrationTestCleanup.DeleteUsersAsync(factory, emails);
        }
    }
}
