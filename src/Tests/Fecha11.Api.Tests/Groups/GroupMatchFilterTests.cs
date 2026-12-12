using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Modules.Groups.Domain;
using Fecha11.Modules.Matches.Domain;
using static Fecha11.Api.Tests.Groups.GroupsManageTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;

namespace Fecha11.Api.Tests.Groups;

/// <summary>
/// Filtro "minha turma" da listagem (spec 0025, R4): <c>fromMyGroups=true</c> em <c>GET /api/v1/matches</c> só traz
/// partidas de organizadores que dividem um grupo (confirmado) com o usuário, nunca as dele nem de convidados que
/// ainda não aceitaram; cada item traz o booleano <c>fromMyGroups</c>, nunca o id do organizador.
/// </summary>
public sealed class GroupMatchFilterTests
{
    private static async Task<JsonElement> ListAsync(HttpClient client, User user, string query)
    {
        using var response = await SendAsync(client, HttpMethod.Get, $"/api/v1/matches?{query}", user.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();
    }

    private static JsonElement? Find(JsonElement list, Guid matchId) =>
        list.GetProperty("items").EnumerateArray().Where(item => item.GetProperty("matchId").GetGuid() == matchId)
            .Select(item => (JsonElement?)item).FirstOrDefault();

    [Fact]
    public async Task Filter_returns_only_matches_organized_by_confirmed_group_peers()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var me = await UserAsync(factory, client, emails, "me");
            var peer = await UserAsync(factory, client, emails, "peer");
            var stranger = await UserAsync(factory, client, emails, "stranger");
            var invitedOnly = await UserAsync(factory, client, emails, "invited");
            var groupId = await CreateGroupAsync(client, me);
            await SeedMemberAsync(factory, groupId, peer.Id, GroupMemberStatus.Member);
            await SeedMemberAsync(factory, groupId, invitedOnly.Id, GroupMemberStatus.Invited);

            var peerMatch = await InsertOccurrenceAsync(factory, peer.Id, 10, MatchApprovalMode.Automatic);
            var ownMatch = await InsertOccurrenceAsync(factory, me.Id, 10, MatchApprovalMode.Automatic);
            var strangerMatch = await InsertOccurrenceAsync(factory, stranger.Id, 10, MatchApprovalMode.Automatic);
            var invitedMatch = await InsertOccurrenceAsync(factory, invitedOnly.Id, 10, MatchApprovalMode.Automatic);

            var list = await ListAsync(client, me, "fromMyGroups=true&pageSize=50");

            var item = Find(list, peerMatch.MatchId);
            Assert.NotNull(item);
            Assert.True(item.Value.GetProperty("fromMyGroups").GetBoolean());
            Assert.Null(Find(list, ownMatch.MatchId));
            Assert.Null(Find(list, strangerMatch.MatchId));
            Assert.Null(Find(list, invitedMatch.MatchId));
            Assert.Equal(1, list.GetProperty("totalCount").GetInt32());

            var raw = list.GetRawText();
            Assert.DoesNotContain(peer.Id.ToString(), raw);
            Assert.DoesNotContain("organizerId", raw, StringComparison.OrdinalIgnoreCase);

            // Combina com os demais filtros (partida paga some com isFree=true) e vale para o outro lado do grupo.
            var combined = await ListAsync(client, me, "fromMyGroups=true&isFree=true&pageSize=50");
            Assert.Equal(1, combined.GetProperty("totalCount").GetInt32());
            var reverse = await ListAsync(client, peer, "fromMyGroups=true&pageSize=50");
            Assert.NotNull(Find(reverse, ownMatch.MatchId));
            Assert.Null(Find(reverse, peerMatch.MatchId));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Filter_without_groups_returns_an_empty_page()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var loner = await UserAsync(factory, client, emails, "loner");
            var other = await UserAsync(factory, client, emails, "other");
            await InsertOccurrenceAsync(factory, other.Id, 10, MatchApprovalMode.Automatic);

            var list = await ListAsync(client, loner, "fromMyGroups=true");

            Assert.Empty(list.GetProperty("items").EnumerateArray());
            Assert.Equal(0, list.GetProperty("totalCount").GetInt32());
            Assert.False(list.GetProperty("hasNextPage").GetBoolean());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Theory]
    [InlineData("True")]
    [InlineData("1")]
    [InlineData("false")]
    [InlineData("")]
    public async Task Any_value_other_than_exact_true_is_ignored_and_the_flag_marks_only_peers(string value)
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var me = await UserAsync(factory, client, emails, "me");
            var peer = await UserAsync(factory, client, emails, "peer");
            var stranger = await UserAsync(factory, client, emails, "stranger");
            var groupId = await CreateGroupAsync(client, me);
            await SeedMemberAsync(factory, groupId, peer.Id, GroupMemberStatus.Member);

            var start = DateTimeOffset.UtcNow.AddDays(400).Date.AddHours(15);
            var startsAt = new DateTimeOffset(start, TimeSpan.Zero);
            var peerMatch = await InsertOccurrenceAsync(factory, peer.Id, 10, MatchApprovalMode.Automatic, startsAt: startsAt);
            var strangerMatch = await InsertOccurrenceAsync(factory, stranger.Id, 10, MatchApprovalMode.Automatic, startsAt: startsAt);

            var date = startsAt.ToOffset(TimeSpan.FromHours(-3)).ToString("yyyy-MM-dd");
            var list = await ListAsync(client, me, $"fromMyGroups={value}&startsOnDate={date}&pageSize=50");

            Assert.True(Find(list, peerMatch.MatchId)!.Value.GetProperty("fromMyGroups").GetBoolean());
            Assert.False(Find(list, strangerMatch.MatchId)!.Value.GetProperty("fromMyGroups").GetBoolean());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }
}
