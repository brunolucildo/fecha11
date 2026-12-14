using System.Net;
using System.Text.Json;
using Fecha11.Api.Tests.Chat;
using Fecha11.Api.Tests.Groups;
using Fecha11.Api.Tests.Notifications;
using static Fecha11.Api.Tests.Messages.ConversationsTests;
using static Fecha11.Api.Tests.Users.UserPhotoLookupTests;

namespace Fecha11.Api.Tests.Messages;

/// <summary>
/// Foto da contraparte nas mensagens diretas (spec 0034, R10): <c>counterpartPhotoUrl</c> ao iniciar, ler e
/// listar; <c>null</c> sem foto ou quando a contraparte bloqueou o chamador; e nenhuma outra superfície
/// (chat da partida, grupos, notificações) ganha foto.
/// </summary>
public sealed class ConversationPhotoTests
{
    private static string NewKey() => $"avatars/{Guid.NewGuid()}.jpg";

    [Fact]
    public async Task Start_read_and_list_show_the_counterpart_photo_without_ids_or_keys_leaking_the_user()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var orgKey = NewKey();
            await SetPhotoKeyAsync(factory, w.Organizer.Id, orgKey);

            // Participante inicia: vê a foto do organizador (e o organizador, sem foto, aparece como null).
            using var start = await CallAsync(client, HttpMethod.Post, BasePath, w.Participant.Token, new { kind = "MatchOrganizer", matchId = w.MatchId });
            var startJson = await JsonAsync(start);
            var id = startJson.GetProperty("id").GetGuid();
            Assert.EndsWith("/" + orgKey, startJson.GetProperty("counterpartPhotoUrl").GetString());
            await SendAsync(client, w.Participant, id, "oi");

            using var read = await CallAsync(client, HttpMethod.Get, $"{BasePath}/{id}/messages", w.Participant.Token);
            var readJson = await JsonAsync(read);
            Assert.EndsWith("/" + orgKey, readJson.GetProperty("counterpartPhotoUrl").GetString());

            using var list = await CallAsync(client, HttpMethod.Get, BasePath, w.Participant.Token);
            var listRaw = await list.Content.ReadAsStringAsync();
            using var listJson = JsonDocument.Parse(listRaw);
            Assert.EndsWith("/" + orgKey, listJson.RootElement.GetProperty("items")[0].GetProperty("counterpartPhotoUrl").GetString());
            Assert.DoesNotContain(w.Organizer.Id.ToString(), listRaw);

            // Do lado do organizador a contraparte (participante) não tem foto.
            using var orgRead = await CallAsync(client, HttpMethod.Get, $"{BasePath}/{id}/messages", w.Organizer.Token);
            Assert.Equal(JsonValueKind.Null, (await JsonAsync(orgRead)).GetProperty("counterpartPhotoUrl").ValueKind);
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task List_with_several_conversations_returns_each_counterpart_photo_and_hides_it_when_that_side_blocked_me()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            // Duas partidas com organizadores diferentes; o participante conversa com os dois.
            var w1 = await WorldAsync(factory, client, emails);
            var w2 = await WorldAsync(factory, client, emails);
            var key1 = NewKey();
            var key2 = NewKey();
            await SetPhotoKeyAsync(factory, w1.Organizer.Id, key1);
            await SetPhotoKeyAsync(factory, w2.Organizer.Id, key2);

            // Usa o participante do mundo 1 como "eu"; o mundo 2 não o conhece como participante, então
            // a conversa 2 é iniciada pelo organizador 2 com o participante 2 e a lista olha do lado do organizador.
            var c1 = await StartAsync(client, w1.Participant, new { kind = "MatchOrganizer", matchId = w1.MatchId });
            await SendAsync(client, w1.Participant, c1, "oi 1");
            var c2 = await StartAsync(client, w2.Participant, new { kind = "MatchOrganizer", matchId = w2.MatchId });
            await SendAsync(client, w2.Participant, c2, "oi 2");

            // Cada participante vê a foto do respectivo organizador.
            foreach (var (user, conversation, key) in new[] { (w1.Participant, c1, key1), (w2.Participant, c2, key2) })
            {
                using var list = await CallAsync(client, HttpMethod.Get, BasePath, user.Token);
                var item = (await JsonAsync(list)).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == conversation);
                Assert.EndsWith("/" + key, item.GetProperty("counterpartPhotoUrl").GetString());
            }

            // Organizador 1 bloqueia o participante: este volta a ver null (lista, leitura e início) e nada mais muda.
            using (var block = await CallAsync(client, HttpMethod.Put, $"{BasePath}/{c1}/block", w1.Organizer.Token))
            {
                Assert.Equal(HttpStatusCode.NoContent, block.StatusCode);
            }

            using var afterList = await CallAsync(client, HttpMethod.Get, BasePath, w1.Participant.Token);
            var afterItem = (await JsonAsync(afterList)).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == c1);
            Assert.Equal(JsonValueKind.Null, afterItem.GetProperty("counterpartPhotoUrl").ValueKind);

            using var afterRead = await CallAsync(client, HttpMethod.Get, $"{BasePath}/{c1}/messages", w1.Participant.Token);
            Assert.Equal(JsonValueKind.Null, (await JsonAsync(afterRead)).GetProperty("counterpartPhotoUrl").ValueKind);

            using var afterStart = await CallAsync(client, HttpMethod.Post, BasePath, w1.Participant.Token, new { kind = "MatchOrganizer", matchId = w1.MatchId });
            Assert.Equal(JsonValueKind.Null, (await JsonAsync(afterStart)).GetProperty("counterpartPhotoUrl").ValueKind);

            // A outra conversa continua com foto.
            using var otherList = await CallAsync(client, HttpMethod.Get, BasePath, w2.Participant.Token);
            var otherItem = (await JsonAsync(otherList)).GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetGuid() == c2);
            Assert.EndsWith("/" + key2, otherItem.GetProperty("counterpartPhotoUrl").GetString());
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Match_chat_groups_notifications_and_anonymous_listing_do_not_carry_any_photo()
    {
        await using var factory = new MessagesTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var w = await WorldAsync(factory, client, emails);
            var key = NewKey();
            foreach (var user in new[] { w.Organizer, w.Participant, w.Stranger })
            {
                await SetPhotoKeyAsync(factory, user.Id, NewKey());
            }

            await SetPhotoKeyAsync(factory, w.Participant.Id, key);

            // Chat da partida.
            using var post = await CallAsync(client, HttpMethod.Post, ChatMessagesTests.ChatPath(w.MatchId, w.OccurrenceId), w.Organizer.Token, new { text = "Bora" });
            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
            using var chat = await CallAsync(client, HttpMethod.Get, ChatMessagesTests.ChatPath(w.MatchId, w.OccurrenceId), w.Participant.Token);
            Assert.Equal(HttpStatusCode.OK, chat.StatusCode);
            AssertNoPhoto(await chat.Content.ReadAsStringAsync());

            // Grupo.
            using var createGroup = await CallAsync(client, HttpMethod.Post, GroupsManageTests.GroupsPath, w.Organizer.Token, new { name = "Turma da Quinta" });
            var groupId = (await JsonAsync(createGroup)).GetProperty("id").GetGuid();
            using var group = await CallAsync(client, HttpMethod.Get, $"{GroupsManageTests.GroupsPath}/{groupId}", w.Organizer.Token);
            Assert.Equal(HttpStatusCode.OK, group.StatusCode);
            AssertNoPhoto(await group.Content.ReadAsStringAsync());

            // Notificações (uma DM gera aviso para o destinatário).
            var conversation = await StartAsync(client, w.Participant, new { kind = "MatchOrganizer", matchId = w.MatchId });
            await SendAsync(client, w.Participant, conversation, "oi");
            using var feed = await CallAsync(client, HttpMethod.Get, NotificationTestSupport.FeedPath, w.Organizer.Token);
            Assert.Equal(HttpStatusCode.OK, feed.StatusCode);
            AssertNoPhoto(await feed.Content.ReadAsStringAsync());

            // Listagem de partidas anônima e autenticada.
            using var anonymous = await CallAsync(client, HttpMethod.Get, "/api/v1/matches?latitude=-23.55&longitude=-46.63&radiusKm=50", null);
            Assert.Equal(HttpStatusCode.OK, anonymous.StatusCode);
            AssertNoPhoto(await anonymous.Content.ReadAsStringAsync());
            using var authenticated = await CallAsync(client, HttpMethod.Get, "/api/v1/matches?latitude=-23.55&longitude=-46.63&radiusKm=50", w.Participant.Token);
            AssertNoPhoto(await authenticated.Content.ReadAsStringAsync());
        }
        finally
        {
            await CleanupAsync(factory, emails);
        }
    }

    private static void AssertNoPhoto(string raw)
    {
        Assert.DoesNotContain("photo", raw, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("avatars/", raw, StringComparison.Ordinal);
    }
}
