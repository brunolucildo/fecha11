using System.Net;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Notifications.NotificationTestSupport;

namespace Fecha11.Api.Tests.Notifications;

/// <summary>
/// Integração de <c>/api/v1/me/notifications</c> (spec 0018, R9–R11) contra
/// Postgres real: autenticação, feed e paginação, contagem de não lidas,
/// marcar como lida (uma/todas), isolamento entre usuários, forma do JSON,
/// renderização por tipo, fallbacks, consultas em lote e os contratos de
/// <see cref="INotificationPublisher"/>.
/// </summary>
public sealed class NotificationsApiTests
{
    private const string ReviewPrefix = "not-api";

    private static readonly string[] AllTypes =
    [
        NotificationTypes.ReservationRequested,
        NotificationTypes.ReservationApproved,
        NotificationTypes.ReservationRejected,
        NotificationTypes.ReservationCancelledByParticipant,
        NotificationTypes.ReservationRemoved,
        NotificationTypes.MatchUpdated,
        NotificationTypes.MatchCancelled,
        NotificationTypes.MatchReminder,
        NotificationTypes.WaitlistInvited,
    ];

    // ---------------------------------------------------------------------
    // Autenticação (R9): 401 sem token, 403 com e-mail não verificado.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Feed_and_unread_count_without_token_return_401()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();

        using var feed = await GetAsync(client, FeedPath, token: null);
        using var unread = await GetAsync(client, UnreadCountPath, token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, feed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unread.StatusCode);
    }

    [Fact]
    public async Task Feed_and_unread_count_for_unverified_email_return_403()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{ReviewPrefix}-unver");

        try
        {
            var userId = await MatchCreationTests.RegisterAsync(client, email);
            var token = MatchCreationTests.SignAccessToken(userId, DefaultTestJwtSigningKey);

            using var feed = await GetAsync(client, FeedPath, token);
            using var unread = await GetAsync(client, UnreadCountPath, token);

            Assert.Equal(HttpStatusCode.Forbidden, feed.StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, unread.StatusCode);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Feed vazio, ordem e contagem (R9).
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Empty_feed_returns_no_items_and_zero_unread()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{ReviewPrefix}-empty");

        try
        {
            var (_, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);

            using var json = await GetJsonAsync(client, FeedPath, token);
            Assert.Equal(0, json.RootElement.GetProperty("items").GetArrayLength());
            Assert.Equal(0, json.RootElement.GetProperty("unreadCount").GetInt32());
            Assert.False(json.RootElement.GetProperty("hasNextPage").GetBoolean());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Feed_is_ordered_by_createdAt_desc_then_id_desc_as_the_database_orders_it()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{ReviewPrefix}-order");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var baseTime = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

            // Dois com o mesmo CreatedAt (desempate por Id) e um mais antigo.
            await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationRejected, createdAt: baseTime);
            await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationRejected, createdAt: baseTime.AddMinutes(5));
            await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationRejected, createdAt: baseTime.AddMinutes(5));

            var expected = await ExpectedOrderAsync(factory, userId);

            using var json = await GetJsonAsync(client, FeedPath + "?pageSize=50", token);
            var actual = json.RootElement.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("id").GetGuid())
                .ToList();

            Assert.Equal(expected, actual);
            var createdAts = json.RootElement.GetProperty("items").EnumerateArray()
                .Select(item => item.GetProperty("createdAt").GetDateTimeOffset())
                .ToList();
            Assert.Equal(createdAts.OrderByDescending(d => d).ToList(), createdAts);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Paginação (R9): padrão 20, máx 50, normalização, passeio sem duplicar.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Pagination_defaults_clamps_and_invalid_values_are_normalized()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{ReviewPrefix}-page");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await InsertManyAsync(factory, userId, 55);

            using (var defaults = await GetJsonAsync(client, FeedPath, token))
            {
                var root = defaults.RootElement;
                Assert.Equal(20, root.GetProperty("items").GetArrayLength());
                Assert.Equal(20, root.GetProperty("pageSize").GetInt32());
                Assert.Equal(1, root.GetProperty("page").GetInt32());
                Assert.True(root.GetProperty("hasNextPage").GetBoolean());
                Assert.Equal(55, root.GetProperty("unreadCount").GetInt32());
            }

            using (var capped = await GetJsonAsync(client, FeedPath + "?pageSize=100", token))
            {
                Assert.Equal(50, capped.RootElement.GetProperty("pageSize").GetInt32());
                Assert.Equal(50, capped.RootElement.GetProperty("items").GetArrayLength());
            }

            foreach (var query in new[] { "?pageSize=0", "?pageSize=abc", "?pageSize=-5" })
            {
                using var json = await GetJsonAsync(client, FeedPath + query, token);
                Assert.Equal(20, json.RootElement.GetProperty("pageSize").GetInt32());
            }

            foreach (var query in new[] { "?page=abc", "?page=0", "?page=-3" })
            {
                using var json = await GetJsonAsync(client, FeedPath + query, token);
                Assert.Equal(1, json.RootElement.GetProperty("page").GetInt32());
            }

            using (var far = await GetJsonAsync(client, FeedPath + "?page=99999", token))
            {
                var root = far.RootElement;
                Assert.Equal(10_000, root.GetProperty("page").GetInt32());
                Assert.Equal(0, root.GetProperty("items").GetArrayLength());
                Assert.False(root.GetProperty("hasNextPage").GetBoolean());
            }
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Walking_pages_returns_every_notification_exactly_once()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{ReviewPrefix}-walk");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            await InsertManyAsync(factory, userId, 55);
            var expected = await ExpectedOrderAsync(factory, userId);

            var seen = new List<Guid>();
            var page = 1;
            while (true)
            {
                using var json = await GetJsonAsync(client, $"{FeedPath}?page={page}&pageSize=7", token);
                seen.AddRange(json.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()));
                if (!json.RootElement.GetProperty("hasNextPage").GetBoolean())
                {
                    break;
                }

                page++;
                Assert.True(page < 20, "Passeio de páginas não terminou.");
            }

            Assert.Equal(55, seen.Count);
            Assert.Equal(55, seen.Distinct().Count());
            Assert.Equal(expected, seen);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Não lidas (R9/R10): feed e endpoint leve batem com o banco.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Unread_count_in_feed_and_endpoint_match_the_database()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{ReviewPrefix}-unread");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            for (var i = 0; i < 5; i++)
            {
                await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationRejected);
            }

            for (var i = 0; i < 2; i++)
            {
                await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationRejected, readAt: DateTimeOffset.UtcNow);
            }

            Assert.Equal(5, await CountUnreadInDbAsync(factory, userId));
            await AssertUnreadAsync(client, token, 5);

            var someId = (await ReadForUserAsync(factory, userId)).First(n => n.ReadAt == null).Id;
            using (var read = await PostAsync(client, $"{FeedPath}/{someId}/read", token))
            {
                Assert.Equal(HttpStatusCode.NoContent, read.StatusCode);
            }

            Assert.Equal(4, await CountUnreadInDbAsync(factory, userId));
            await AssertUnreadAsync(client, token, 4);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Marcar como lida (R10/R11).
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Marking_read_is_idempotent_and_keeps_the_first_read_time()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{ReviewPrefix}-idem");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var id = await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationRejected);

            using (var first = await PostAsync(client, $"{FeedPath}/{id}/read", token))
            {
                Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
            }

            var readAt = (await ReadForUserAsync(factory, userId)).Single().ReadAt;
            Assert.NotNull(readAt);

            using (var second = await PostAsync(client, $"{FeedPath}/{id}/read", token))
            {
                Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
            }

            Assert.Equal(readAt, (await ReadForUserAsync(factory, userId)).Single().ReadAt);

            using var json = await GetJsonAsync(client, FeedPath, token);
            Assert.True(json.RootElement.GetProperty("items")[0].GetProperty("isRead").GetBoolean());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Marking_another_users_or_missing_notification_returns_404_and_changes_nothing()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailA = UniqueEmail($"{ReviewPrefix}-own-a");
        var emailB = UniqueEmail($"{ReviewPrefix}-own-b");

        try
        {
            var (_, tokenA) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailB);
            var idOfB = await InsertNotificationAsync(factory, userB, NotificationTypes.ReservationRejected);

            using (var other = await PostAsync(client, $"{FeedPath}/{idOfB}/read", tokenA))
            {
                Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
            }

            using (var missing = await PostAsync(client, $"{FeedPath}/{Guid.NewGuid()}/read", tokenA))
            {
                Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            }

            Assert.Null((await ReadForUserAsync(factory, userB)).Single().ReadAt);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailA);
            await MatchCreationTests.CleanupAsync(factory, emailB);
        }
    }

    [Fact]
    public async Task Read_all_marks_only_the_callers_notifications()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailA = UniqueEmail($"{ReviewPrefix}-all-a");
        var emailB = UniqueEmail($"{ReviewPrefix}-all-b");

        try
        {
            var (userA, tokenA) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, tokenB) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailB);
            await InsertManyAsync(factory, userA, 3);
            await InsertManyAsync(factory, userB, 2);

            using (var response = await PostAsync(client, FeedPath + "/read-all", tokenA))
            {
                Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            }

            Assert.Equal(0, await CountUnreadInDbAsync(factory, userA));
            Assert.Equal(2, await CountUnreadInDbAsync(factory, userB));
            await AssertUnreadAsync(client, tokenA, 0);
            await AssertUnreadAsync(client, tokenB, 2);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailA);
            await MatchCreationTests.CleanupAsync(factory, emailB);
        }
    }

    [Fact]
    public async Task Feed_never_shows_another_users_notifications()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailA = UniqueEmail($"{ReviewPrefix}-iso-a");
        var emailB = UniqueEmail($"{ReviewPrefix}-iso-b");

        try
        {
            var (userA, tokenA) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailB);
            var idOfB = await InsertNotificationAsync(factory, userB, NotificationTypes.ReservationRejected);
            await InsertNotificationAsync(factory, userA, NotificationTypes.ReservationRejected);

            using var json = await GetJsonAsync(client, FeedPath + "?pageSize=50", tokenA);
            var ids = json.RootElement.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ToList();

            Assert.Single(ids);
            Assert.DoesNotContain(idOfB, ids);
            Assert.Equal(1, json.RootElement.GetProperty("unreadCount").GetInt32());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailA);
            await MatchCreationTests.CleanupAsync(factory, emailB);
        }
    }

    // ---------------------------------------------------------------------
    // Forma do JSON (R11): só as chaves do contrato, sem payload nem ids de terceiros.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Raw_json_exposes_only_contract_keys_and_no_third_party_ids()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailA = UniqueEmail($"{ReviewPrefix}-json-a");
        var emailB = UniqueEmail($"{ReviewPrefix}-json-b");

        try
        {
            var (userA, tokenA) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailA);
            var (actorB, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailB);
            await SetFullNameAsync(factory, actorB, "Carlos Pereira Lima");
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, userA, totalCapacity: 5);
            await InsertNotificationAsync(factory, userA, NotificationTypes.ReservationRequested, new Dictionary<string, string>
            {
                ["matchId"] = fixture.MatchId.ToString(),
                ["occurrenceId"] = fixture.OccurrenceId.ToString(),
                ["actorUserId"] = actorB.ToString(),
            });

            using var response = await GetAsync(client, FeedPath, tokenA);
            var raw = await response.Content.ReadAsStringAsync();

            using var json = JsonDocument.Parse(raw);
            var item = json.RootElement.GetProperty("items")[0];
            Assert.Equal(
                new[] { "id", "type", "text", "link", "createdAt", "isRead" },
                item.EnumerateObject().Select(p => p.Name).ToArray());

            Assert.DoesNotContain("payload", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("userId", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("actorUserId", raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(actorB.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            // O nome aparece só no formato curto ("Carlos L."), nunca o sobrenome completo.
            Assert.Contains("Carlos L. pediu vaga", raw);
            Assert.DoesNotContain("Pereira", raw);
            Assert.DoesNotContain(userA.ToString(), raw, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailA);
            await MatchCreationTests.CleanupAsync(factory, emailB);
        }
    }

    // ---------------------------------------------------------------------
    // Renderização por tipo (R9): texto pt-BR e link relativo, nomes resolvidos na leitura.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Each_of_the_nine_types_renders_text_and_relative_link_with_resolved_names()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailUser = UniqueEmail($"{ReviewPrefix}-render-u");
        var emailActor = UniqueEmail($"{ReviewPrefix}-render-a");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailUser);
            var (actorId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailActor);
            await SetFullNameAsync(factory, actorId, "Jogador Silva");

            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, userId, totalCapacity: 5);
            await SetMatchNameAsync(factory, fixture.MatchId, "Pelada Teste");
            var m = fixture.MatchId.ToString();
            var o = fixture.OccurrenceId.ToString();
            var actor = actorId.ToString();
            var t = DateTimeOffset.UtcNow.AddMinutes(-30);

            await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationRequested, Pay(m, o, actor), t.AddMinutes(1));
            await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationApproved, Pay(m, o), t.AddMinutes(2));
            await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationRejected, Pay(m, o), t.AddMinutes(3));
            await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationCancelledByParticipant, Pay(m, o, actor), t.AddMinutes(4));
            await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationRemoved, Pay(m, o, actor), t.AddMinutes(5));
            await InsertNotificationAsync(factory, userId, NotificationTypes.MatchUpdated, Pay(m, o, actor), t.AddMinutes(6));
            await InsertNotificationAsync(factory, userId, NotificationTypes.MatchCancelled, Pay(m, o), t.AddMinutes(7));
            await InsertNotificationAsync(factory, userId, NotificationTypes.MatchReminder, Pay(m, o), t.AddMinutes(8));
            await InsertNotificationAsync(factory, userId, NotificationTypes.WaitlistInvited, Pay(m, o), t.AddMinutes(9));
            // Série: a produção sempre grava a ocorrência representante; sem occurrenceCount
            // o texto é de partida única, então a contagem vai junto com a representante.
            await InsertNotificationAsync(
                factory,
                userId,
                NotificationTypes.MatchCancelled,
                new Dictionary<string, string> { ["matchId"] = m, ["occurrenceId"] = o, ["occurrenceCount"] = "3" },
                t.AddMinutes(10));
            await InsertNotificationAsync(
                factory,
                userId,
                NotificationTypes.MatchUpdated,
                new Dictionary<string, string> { ["matchId"] = m, ["occurrenceId"] = o, ["actorUserId"] = actor, ["occurrenceCount"] = "4" },
                t.AddMinutes(11));

            using var json = await GetJsonAsync(client, FeedPath + "?pageSize=50", token);
            var items = json.RootElement.GetProperty("items").EnumerateArray()
                .Select(i => (
                    Type: i.GetProperty("type").GetString()!,
                    Text: i.GetProperty("text").GetString()!,
                    Link: i.GetProperty("link").GetString()))
                .ToList();

            var link = $"/matches/{m}?occurrenceId={o}";
            var series = $"/matches/{m}";

            Assert.Contains(items, i => i.Type == NotificationTypes.ReservationRequested
                && i.Text == "Jogador S. pediu vaga em Pelada Teste"
                && i.Link == link + "#pedidos");
            Assert.Contains(items, i => i.Type == NotificationTypes.ReservationApproved
                && i.Text == "Sua vaga em Pelada Teste foi confirmada"
                && i.Link == link);
            Assert.Contains(items, i => i.Type == NotificationTypes.ReservationRejected
                && i.Text == "Seu pedido de vaga em Pelada Teste não foi aceito"
                && i.Link == link);
            Assert.Contains(items, i => i.Type == NotificationTypes.ReservationCancelledByParticipant
                && i.Text == "Jogador S. cancelou a vaga em Pelada Teste");
            Assert.Contains(items, i => i.Type == NotificationTypes.ReservationRemoved
                && i.Text == "Você foi removido de Pelada Teste");
            Assert.Contains(items, i => i.Type == NotificationTypes.MatchUpdated
                && i.Text == "A partida Pelada Teste foi atualizada");
            Assert.Contains(items, i => i.Type == NotificationTypes.MatchCancelled
                && i.Text == "A partida Pelada Teste foi cancelada"
                && i.Link == link);
            Assert.Contains(items, i => i.Type == NotificationTypes.MatchReminder
                && i.Text == "Pelada Teste começa em breve"
                && i.Link == link);
            Assert.Contains(items, i => i.Type == NotificationTypes.WaitlistInvited
                && i.Text == "Abriu vaga em Pelada Teste: você foi convidado");
            Assert.Contains(items, i => i.Type == NotificationTypes.MatchCancelled
                && i.Text == "A série de Pelada Teste foi cancelada (3 datas)"
                && i.Link == series);
            Assert.Contains(items, i => i.Type == NotificationTypes.MatchUpdated
                && i.Text == "A partida Pelada Teste foi atualizada"
                && i.Link == series);

            Assert.All(items, i => Assert.StartsWith("/", i.Link ?? "/"));
            Assert.All(items, i => Assert.DoesNotContain("http", i.Link ?? string.Empty));
            Assert.Equal(AllTypes.Length + 2, items.Count);
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailUser);
            await MatchCreationTests.CleanupAsync(factory, emailActor);
        }
    }

    [Fact]
    public async Task Series_cancelled_down_to_one_date_renders_as_single_match_with_occurrence_link()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{ReviewPrefix}-series1");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(factory, userId, totalCapacity: 5);
            await SetMatchNameAsync(factory, fixture.MatchId, "Pelada Série");

            // Como o use case grava: contagem só quando há mais de uma data.
            await InsertNotificationAsync(factory, userId, NotificationTypes.MatchCancelled, new Dictionary<string, string>
            {
                ["matchId"] = fixture.MatchId.ToString(),
                ["occurrenceId"] = fixture.OccurrenceId.ToString(),
            });

            using var json = await GetJsonAsync(client, FeedPath, token);
            var item = json.RootElement.GetProperty("items")[0];
            Assert.Equal("A partida Pelada Série foi cancelada", item.GetProperty("text").GetString());
            Assert.Equal(
                $"/matches/{fixture.MatchId}?occurrenceId={fixture.OccurrenceId}",
                item.GetProperty("link").GetString());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Fallbacks (R9): sem nome, ocorrência/partida removida, tipo desconhecido.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Fallbacks_for_missing_names_removed_occurrence_and_unknown_type_are_safe()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emailUser = UniqueEmail($"{ReviewPrefix}-fb-u");
        var emailNameless = UniqueEmail($"{ReviewPrefix}-fb-n");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailUser);
            var (nameless, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailNameless);
            await SetFullNameAsync(factory, nameless, "   ");
            var unknownActor = Guid.NewGuid();
            var missingMatch = Guid.NewGuid();
            var missingOccurrence = Guid.NewGuid();
            var t = DateTimeOffset.UtcNow.AddMinutes(-10);

            await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationRequested,
                Pay(missingMatch.ToString(), missingOccurrence.ToString(), nameless.ToString()), t);
            await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationApproved,
                Pay(missingMatch.ToString(), missingOccurrence.ToString()), t.AddMinutes(1));
            await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationCancelledByParticipant,
                Pay(missingMatch.ToString(), missingOccurrence.ToString(), unknownActor.ToString()), t.AddMinutes(2));
            await InsertNotificationAsync(factory, userId, "SomeFutureType",
                new Dictionary<string, string> { ["secret"] = "x" }, t.AddMinutes(3));
            // Tipo desconhecido COM matchId/occurrenceId: o link deve ser null (A1), nunca um link montado.
            await InsertNotificationAsync(factory, userId, "SomeFutureTypeWithIds",
                new Dictionary<string, string>
                {
                    ["matchId"] = missingMatch.ToString(),
                    ["occurrenceId"] = missingOccurrence.ToString(),
                    ["secret"] = "y",
                }, t.AddMinutes(-1));

            using var json = await GetJsonAsync(client, FeedPath + "?pageSize=50", token);
            var items = json.RootElement.GetProperty("items").EnumerateArray().ToList();

            Assert.Equal("Você tem uma nova notificação", items[0].GetProperty("text").GetString());
            Assert.Equal("Participante cancelou a vaga em uma partida", items[1].GetProperty("text").GetString());
            Assert.Equal("Sua vaga em uma partida foi confirmada", items[2].GetProperty("text").GetString());
            Assert.Equal("Participante pediu vaga em uma partida", items[3].GetProperty("text").GetString());

            Assert.Equal($"/matches/{missingMatch}?occurrenceId={missingOccurrence}#pedidos", items[3].GetProperty("link").GetString());

            // Último item (mais antigo): tipo desconhecido com ids -> link null e texto genérico.
            Assert.Equal("Você tem uma nova notificação", items[4].GetProperty("text").GetString());
            Assert.Equal(JsonValueKind.Null, items[4].GetProperty("link").ValueKind);

            Assert.All(items.Where(i => i.GetProperty("link").ValueKind == JsonValueKind.String),
                i => Assert.StartsWith("/", i.GetProperty("link").GetString()));
            Assert.DoesNotContain("secret", json.RootElement.GetRawText());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailUser);
            await MatchCreationTests.CleanupAsync(factory, emailNameless);
        }
    }

    // ---------------------------------------------------------------------
    // Consultas em lote (sem N+1): 20 itens com 20 atores e 20 ocorrências distintos.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Feed_page_resolves_names_and_occurrences_in_batch_not_per_item()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{ReviewPrefix}-nplus");

        try
        {
            var (userId, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            for (var i = 0; i < 20; i++)
            {
                await InsertNotificationAsync(factory, userId, NotificationTypes.ReservationRequested, new Dictionary<string, string>
                {
                    ["matchId"] = Guid.NewGuid().ToString(),
                    ["occurrenceId"] = Guid.NewGuid().ToString(),
                    ["actorUserId"] = Guid.NewGuid().ToString(),
                });
            }

            var logsBefore = factory.Logs.Entries.Count;
            using var json = await GetJsonAsync(client, FeedPath, token);
            Assert.Equal(20, json.RootElement.GetProperty("items").GetArrayLength());

            // Comandos SQL do EF registrados durante esta requisição (texto no log "Executed DbCommand").
            var commands = factory.Logs.Entries.Skip(logsBefore)
                .Where(entry => entry.Contains("Executed DbCommand"))
                .ToList();
            Assert.True(commands.Any(c => c.Contains("\"Notifications\"")), "O log do EF não registrou a consulta do feed.");
            Assert.Equal(2, commands.Count(c => c.Contains("\"Notifications\"")));
            Assert.Equal(1, commands.Count(c => c.Contains("\"UserProfiles\"")));
            Assert.Equal(1, commands.Count(c => c.Contains("\"MatchOccurrences\"")));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    // ---------------------------------------------------------------------
    // Contratos de INotificationPublisher e mapeamento (DI, tabela, índices).
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Publisher_ignores_self_notification_and_deduplicates_within_one_save()
    {
        await using var factory = new NotificationTestFactory();
        var emailA = UniqueEmail($"{ReviewPrefix}-pub-a");
        var emailB = UniqueEmail($"{ReviewPrefix}-pub-b");

        try
        {
            using var client = factory.CreateClient();
            var (userA, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailA);
            var (userB, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, emailB);
            var matchId = Guid.NewGuid();
            var occurrenceId = Guid.NewGuid();

            using var scope = factory.Services.CreateScope();
            var publisher = scope.ServiceProvider.GetRequiredService<INotificationPublisher>();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

            publisher.Publish(new NotificationRequest(NotificationTypes.ReservationRequested, userA, userA, matchId, occurrenceId, null));
            Assert.Empty(db.ChangeTracker.Entries<Notification>());

            publisher.Publish(new NotificationRequest(NotificationTypes.ReservationRequested, userB, userA, matchId, occurrenceId, null));
            publisher.Publish(new NotificationRequest(NotificationTypes.ReservationRequested, userB, userA, matchId, occurrenceId, null));

            Assert.Single(db.ChangeTracker.Entries<Notification>());
            Assert.Equal(0, await CountAsync(factory, userB));

            await db.SaveChangesAsync();

            var rows = await ReadForUserAsync(factory, userB);
            var row = Assert.Single(rows);
            Assert.Equal(NotificationTypes.ReservationRequested, row.Type);
            Assert.Equal(
                new[] { "actorUserId", "matchId", "occurrenceId" },
                row.Payload.Keys.Order().ToArray());
            Assert.Equal(userA.ToString(), row.Payload["actorUserId"]);
            Assert.DoesNotContain("matchName", row.Payload.Keys);
            Assert.Null(row.DedupeKey);
            Assert.Equal(0, await CountAsync(factory, userA));
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, emailA);
            await MatchCreationTests.CleanupAsync(factory, emailB);
        }
    }

    [Fact]
    public async Task Publisher_without_actor_stores_no_actor_key_and_is_not_persisted_before_save()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var email = UniqueEmail($"{ReviewPrefix}-pub-sys");

        try
        {
            var (userId, _) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
            var matchId = Guid.NewGuid();

            using var scope = factory.Services.CreateScope();
            var publisher = scope.ServiceProvider.GetRequiredService<INotificationPublisher>();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

            publisher.Publish(new NotificationRequest(NotificationTypes.ReservationApproved, userId, null, matchId, null, null));
            Assert.Equal(0, await db.Set<Notification>().AsNoTracking().CountAsync(n => n.UserId == userId));

            await db.SaveChangesAsync();
            var row = Assert.Single(await ReadForUserAsync(factory, userId));
            Assert.Equal(new[] { "matchId" }, row.Payload.Keys.ToArray());
        }
        finally
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public void Notifications_module_is_registered_in_di_and_mapped_in_the_model()
    {
        using var factory = new NotificationTestFactory();
        using var scope = factory.Services.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetService<INotificationPublisher>());
        Assert.NotNull(scope.ServiceProvider.GetService<Fecha11.Modules.Notifications.Application.SendMatchRemindersJob>());

        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var entity = db.Model.FindEntityType(typeof(Notification));
        Assert.NotNull(entity);
        Assert.Equal("Notifications", entity.GetTableName());
        Assert.Contains(entity.GetIndexes(), i => i.IsUnique && i.GetDatabaseName() == "UX_Notifications_UserId_Type_DedupeKey");
        Assert.Contains(entity.GetForeignKeys(), fk => fk.PrincipalEntityType.GetTableName() == "AspNetUsers");
    }

    // ---------------------------------------------------------------------
    // Auxiliares locais.
    // ---------------------------------------------------------------------

    private static Dictionary<string, string> Pay(string matchId, string occurrenceId, string? actorId = null)
    {
        var payload = new Dictionary<string, string>
        {
            ["matchId"] = matchId,
            ["occurrenceId"] = occurrenceId,
        };
        if (actorId is not null)
        {
            payload["actorUserId"] = actorId;
        }

        return payload;
    }

    private static async Task InsertManyAsync(WebApplicationFactory<Program> factory, Guid userId, int count)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var baseTime = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
        for (var i = 0; i < count; i++)
        {
            db.Set<Notification>().Add(new Notification
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Type = NotificationTypes.ReservationRejected,
                PayloadJson = "{}",
                CreatedAt = baseTime.AddMinutes(i),
            });
        }

        await db.SaveChangesAsync();
    }

    private static async Task<int> CountUnreadInDbAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Notification>().CountAsync(n => n.UserId == userId && n.ReadAt == null);
    }

    private static async Task<List<Guid>> ExpectedOrderAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        // A ordem de referência é a do próprio Postgres (uuid byte a byte), não a de Guid.CompareTo.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Notification>()
            .AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Select(n => n.Id)
            .ToListAsync();
    }

    private static async Task AssertUnreadAsync(HttpClient client, string token, int expected)
    {
        using var feed = await GetJsonAsync(client, FeedPath, token);
        Assert.Equal(expected, feed.RootElement.GetProperty("unreadCount").GetInt32());

        using var count = await GetJsonAsync(client, UnreadCountPath, token);
        Assert.Equal(expected, count.RootElement.GetProperty("unreadCount").GetInt32());
    }

}
