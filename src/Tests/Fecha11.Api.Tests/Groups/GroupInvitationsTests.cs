using System.Net;
using System.Text.Json;
using System.Net.Http.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Groups.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Groups.GroupsManageTests;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Notifications.NotificationTestSupport;

namespace Fecha11.Api.Tests.Groups;

/// <summary>
/// Convites de grupo (spec 0024, R2–R4, ADR 0028): busca por e-mail ou nome completo exatos, só o criador convida,
/// aceite/recusa/cancelamento, limite de 50, concorrência (trava por grupo) e privacidade da resposta.
/// </summary>
public sealed class GroupInvitationsTests
{
    private static string InvitePath(Guid groupId) => $"{GroupsPath}/{groupId}/invitations";

    private static async Task<HttpResponseMessage> InviteAsync(HttpClient client, Guid groupId, User owner, string? query) =>
        await SendAsync(client, HttpMethod.Post, InvitePath(groupId), owner.Token, new { query });

    private static async Task<JsonElement> MyInvitationsAsync(HttpClient client, User user)
    {
        using var response = await SendAsync(client, HttpMethod.Get, $"{GroupsPath}/invitations", user.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<int> RowsAsync(WebApplicationFactory<Program> factory, Guid groupId, GroupMemberStatus status)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<GroupMember>().CountAsync(m => m.GroupId == groupId && m.Status == status);
    }

    [Fact]
    public async Task Owner_invites_by_exact_email_and_the_invitee_accepts_and_becomes_a_member()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var friend = await UserAsync(factory, client, emails, "friend");
            await SetFullNameAsync(factory, friend.Id, "Rafael Moreira");
            var id = await CreateGroupAsync(client, owner);

            // E-mail com caixa diferente e espaços extras ainda é "exato" (normalizado).
            using var invite = await InviteAsync(client, id, owner, $"  {friend.Email.ToUpperInvariant()} ");
            Assert.Equal(HttpStatusCode.Created, invite.StatusCode);
            var raw = await invite.Content.ReadAsStringAsync();
            Assert.DoesNotContain(friend.Id.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("@", raw);
            var created = JsonDocument.Parse(raw).RootElement;
            Assert.Equal("Rafael M.", created.GetProperty("displayName").GetString());

            // Pendente: criador vê o convite; convidado vê em "meus convites" e ainda não vê o grupo.
            var asOwner = await DetailAsync(client, id, owner);
            Assert.Single(asOwner.GetProperty("invitations").EnumerateArray());
            Assert.Single(asOwner.GetProperty("members").EnumerateArray());
            var mine = (await MyInvitationsAsync(client, friend)).GetProperty("items").EnumerateArray().Single();
            Assert.Equal(id, mine.GetProperty("groupId").GetGuid());
            Assert.Equal("Turma da Quinta", mine.GetProperty("groupName").GetString());
            Assert.False(string.IsNullOrWhiteSpace(mine.GetProperty("creatorDisplayName").GetString()));
            using var early = await SendAsync(client, HttpMethod.Get, $"{GroupsPath}/{id}", friend.Token);
            Assert.Equal(HttpStatusCode.NotFound, early.StatusCode);

            using var accept = await SendAsync(client, HttpMethod.Post, $"{InvitePath(id)}/accept", friend.Token);
            Assert.Equal(HttpStatusCode.NoContent, accept.StatusCode);

            var after = await DetailAsync(client, id, owner);
            Assert.Equal(2, after.GetProperty("members").GetArrayLength());
            Assert.Empty(after.GetProperty("invitations").EnumerateArray());
            Assert.Empty((await MyInvitationsAsync(client, friend)).GetProperty("items").EnumerateArray());
            Assert.Equal(2, (await DetailAsync(client, id, friend)).GetProperty("members").GetArrayLength());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Owner_invites_by_exact_name_ignoring_case_but_not_accents_and_never_by_partial()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var friend = await UserAsync(factory, client, emails, "friend");
            await SetFullNameAsync(factory, friend.Id, "José da Silva");
            var id = await CreateGroupAsync(client, owner);

            foreach (var partial in new[] { "José", "José da", "Jose da Silva", "silva", "jos" })
            {
                using var miss = await InviteAsync(client, id, owner, partial);
                Assert.Equal(HttpStatusCode.NotFound, miss.StatusCode);
                Assert.Equal("https://fecha11.app/errors/user-not-found", await ProblemTypeAsync(miss));
            }

            using var ok = await InviteAsync(client, id, owner, "  josé   DA silva ");
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
            Assert.Equal(1, await RowsAsync(factory, id, GroupMemberStatus.Invited));

            using var partialEmail = await InviteAsync(client, id, owner, friend.Email[..6] + "@");
            Assert.Equal(HttpStatusCode.NotFound, partialEmail.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Homonyms_are_ambiguous_unless_only_one_is_verified_and_unverified_accounts_are_never_found()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        var unverifiedEmail = UniqueEmail("groups-unv");
        emails.Add(unverifiedEmail);
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var a = await UserAsync(factory, client, emails, "a");
            var b = await UserAsync(factory, client, emails, "b");
            var unverifiedId = await MatchCreationTests.RegisterAsync(client, unverifiedEmail);
            foreach (var userId in new[] { a.Id, b.Id, unverifiedId })
            {
                await SetFullNameAsync(factory, userId, "Carlos Homônimo");
            }

            var id = await CreateGroupAsync(client, owner);

            using var ambiguous = await InviteAsync(client, id, owner, "Carlos Homônimo");
            Assert.Equal(HttpStatusCode.Conflict, ambiguous.StatusCode);
            Assert.Equal("https://fecha11.app/errors/user-ambiguous", await ProblemTypeAsync(ambiguous));

            // Conta não verificada: nem por e-mail nem por nome (o 404 é o mesmo de inexistente).
            using var byEmail = await InviteAsync(client, id, owner, unverifiedEmail);
            Assert.Equal(HttpStatusCode.NotFound, byEmail.StatusCode);
            using var unknown = await InviteAsync(client, id, owner, "ninguem@example.com");
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Equal(await ProblemTypeAsync(byEmail), await ProblemTypeAsync(unknown));

            // Com um só verificado entre os homônimos, o nome basta.
            await SetFullNameAsync(factory, b.Id, "Outro Nome");
            using var ok = await InviteAsync(client, id, owner, "Carlos Homônimo");
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Invite_errors_self_duplicate_member_invalid_query_and_permissions()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var member = await UserAsync(factory, client, emails, "member");
            var friend = await UserAsync(factory, client, emails, "friend");
            var stranger = await UserAsync(factory, client, emails, "stranger");
            await SetFullNameAsync(factory, owner.Id, "Dona Do Grupo");
            var id = await CreateGroupAsync(client, owner);
            await SeedMemberAsync(factory, id, member.Id, GroupMemberStatus.Member);

            using var self = await InviteAsync(client, id, owner, owner.Email);
            Assert.Equal(HttpStatusCode.BadRequest, self.StatusCode);
            using var selfByName = await InviteAsync(client, id, owner, "Dona Do Grupo");
            Assert.Equal(HttpStatusCode.BadRequest, selfByName.StatusCode);
            Assert.Equal("https://fecha11.app/errors/cannot-invite-self", await ProblemTypeAsync(selfByName));

            using var already = await InviteAsync(client, id, owner, member.Email);
            Assert.Equal(HttpStatusCode.Conflict, already.StatusCode);
            Assert.Equal("https://fecha11.app/errors/already-member", await ProblemTypeAsync(already));

            using var first = await InviteAsync(client, id, owner, friend.Email);
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);
            using var twice = await InviteAsync(client, id, owner, friend.Email);
            Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
            Assert.Equal("https://fecha11.app/errors/already-invited", await ProblemTypeAsync(twice));

            foreach (var query in new[] { null, "", "   ", new string('a', 255), "tab\tname" })
            {
                using var invalid = await InviteAsync(client, id, owner, query);
                Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
                Assert.Equal("https://fecha11.app/errors/invalid-invite-query", await ProblemTypeAsync(invalid));
            }

            // Membro comum não convida (403); quem não é membro nem sonda contas (404 antes de qualquer busca).
            using var byMember = await InviteAsync(client, id, member, friend.Email);
            Assert.Equal(HttpStatusCode.Forbidden, byMember.StatusCode);
            using var byStranger = await InviteAsync(client, id, stranger, "naoexiste@example.com");
            Assert.Equal(HttpStatusCode.NotFound, byStranger.StatusCode);
            Assert.Equal("https://fecha11.app/errors/group-not-found", await ProblemTypeAsync(byStranger));
            using var unknownGroup = await InviteAsync(client, Guid.NewGuid(), owner, friend.Email);
            Assert.Equal(HttpStatusCode.NotFound, unknownGroup.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Decline_deletes_the_invitation_and_cancel_is_owner_only_and_allows_reinviting()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var member = await UserAsync(factory, client, emails, "member");
            var decliner = await UserAsync(factory, client, emails, "decliner");
            var canceled = await UserAsync(factory, client, emails, "canceled");
            var id = await CreateGroupAsync(client, owner);
            await SeedMemberAsync(factory, id, member.Id, GroupMemberStatus.Member);

            using var inviteDecliner = await InviteAsync(client, id, owner, decliner.Email);
            using var inviteCanceled = await InviteAsync(client, id, owner, canceled.Email);
            var canceledRow = (await inviteCanceled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("memberId").GetGuid();

            using var decline = await SendAsync(client, HttpMethod.Post, $"{InvitePath(id)}/decline", decliner.Token);
            Assert.Equal(HttpStatusCode.NoContent, decline.StatusCode);
            Assert.Equal(1, await RowsAsync(factory, id, GroupMemberStatus.Invited));
            using var again = await SendAsync(client, HttpMethod.Post, $"{InvitePath(id)}/decline", decliner.Token);
            Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
            Assert.Equal("https://fecha11.app/errors/invitation-not-found", await ProblemTypeAsync(again));
            using var acceptWithout = await SendAsync(client, HttpMethod.Post, $"{InvitePath(id)}/accept", decliner.Token);
            Assert.Equal(HttpStatusCode.NotFound, acceptWithout.StatusCode);

            using var byMember = await SendAsync(client, HttpMethod.Delete, $"{InvitePath(id)}/{canceledRow}", member.Token);
            Assert.Equal(HttpStatusCode.Forbidden, byMember.StatusCode);
            using var cancel = await SendAsync(client, HttpMethod.Delete, $"{InvitePath(id)}/{canceledRow}", owner.Token);
            Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
            using var cancelAgain = await SendAsync(client, HttpMethod.Delete, $"{InvitePath(id)}/{canceledRow}", owner.Token);
            Assert.Equal(HttpStatusCode.NotFound, cancelAgain.StatusCode);
            Assert.Empty((await MyInvitationsAsync(client, canceled)).GetProperty("items").EnumerateArray());

            using var reinvite = await InviteAsync(client, id, owner, canceled.Email);
            Assert.Equal(HttpStatusCode.Created, reinvite.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Removed_members_can_be_invited_again_and_get_no_access_meanwhile()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var friend = await UserAsync(factory, client, emails, "friend");
            var id = await CreateGroupAsync(client, owner);
            using var invite = await InviteAsync(client, id, owner, friend.Email);
            using var accept = await SendAsync(client, HttpMethod.Post, $"{InvitePath(id)}/accept", friend.Token);
            var friendRow = (await DetailAsync(client, id, owner)).GetProperty("members").EnumerateArray()
                .Single(m => !m.GetProperty("isMe").GetBoolean()).GetProperty("memberId").GetGuid();

            using var remove = await SendAsync(client, HttpMethod.Delete, $"{GroupsPath}/{id}/members/{friendRow}", owner.Token);
            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
            using var lost = await SendAsync(client, HttpMethod.Get, $"{GroupsPath}/{id}", friend.Token);
            Assert.Equal(HttpStatusCode.NotFound, lost.StatusCode);

            using var again = await InviteAsync(client, id, owner, friend.Email);
            Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task The_group_holds_at_most_50_between_members_and_pending_invites_even_in_parallel()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var id = await CreateGroupAsync(client, owner);
            var first = await UserAsync(factory, client, emails, "first");
            var second = await UserAsync(factory, client, emails, "second");

            // 1 criador + 48 membros de preenchimento = 49 ocupadas; só cabe mais uma pessoa.
            for (var i = 0; i < 48; i++)
            {
                var email = UniqueEmail($"groups-fill{i}");
                emails.Add(email);
                var userId = Guid.NewGuid();
                using (var scope = factory.Services.CreateScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                    db.Users.Add(new Fecha11.Modules.Identity.Domain.ApplicationUser
                    {
                        Id = userId,
                        UserName = email,
                        NormalizedUserName = email.ToUpperInvariant(),
                        Email = email,
                        NormalizedEmail = email.ToUpperInvariant(),
                        EmailConfirmed = true,
                        SecurityStamp = Guid.NewGuid().ToString(),
                    });
                    await db.SaveChangesAsync();
                }

                await SeedMemberAsync(factory, id, userId, GroupMemberStatus.Member);
            }

            // Duas pessoas diferentes ao mesmo tempo, com uma única vaga: exatamente um convite entra.
            var statuses = await Task.WhenAll(new[] { first, second }.Select(async target =>
            {
                using var response = await InviteAsync(client, id, owner, target.Email);
                var type = response.StatusCode == HttpStatusCode.Conflict ? await ProblemTypeAsync(response) : null;
                return (response.StatusCode, type);
            }));

            Assert.Equal(1, statuses.Count(s => s.StatusCode == HttpStatusCode.Created));
            var refused = Assert.Single(statuses, s => s.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal("https://fecha11.app/errors/group-full", refused.type);
            Assert.Equal(50, await RowsAsync(factory, id, GroupMemberStatus.Member) + await RowsAsync(factory, id, GroupMemberStatus.Invited));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Parallel_invites_to_the_same_person_create_one_row_and_parallel_accepts_one_member()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var friend = await UserAsync(factory, client, emails, "friend");
            var id = await CreateGroupAsync(client, owner);

            var invites = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
            {
                using var response = await InviteAsync(client, id, owner, friend.Email);
                return response.StatusCode;
            }));
            Assert.Equal(1, invites.Count(s => s == HttpStatusCode.Created));
            Assert.Equal(3, invites.Count(s => s == HttpStatusCode.Conflict));
            Assert.Equal(1, await RowsAsync(factory, id, GroupMemberStatus.Invited));

            var accepts = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ =>
            {
                using var response = await SendAsync(client, HttpMethod.Post, $"{InvitePath(id)}/accept", friend.Token);
                return response.StatusCode;
            }));
            Assert.Equal(1, accepts.Count(s => s == HttpStatusCode.NoContent));
            Assert.Equal(3, accepts.Count(s => s == HttpStatusCode.NotFound));
            Assert.Equal(2, await RowsAsync(factory, id, GroupMemberStatus.Member));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Accept_races_with_cancel_and_with_deleting_the_group_end_in_a_consistent_state()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var friend = await UserAsync(factory, client, emails, "friend");
            var other = await UserAsync(factory, client, emails, "other");

            var id = await CreateGroupAsync(client, owner);
            using var invite = await InviteAsync(client, id, owner, friend.Email);
            var row = (await invite.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("memberId").GetGuid();
            var cancelVsAccept = await Task.WhenAll(
                SendAsync(client, HttpMethod.Delete, $"{InvitePath(id)}/{row}", owner.Token),
                SendAsync(client, HttpMethod.Post, $"{InvitePath(id)}/accept", friend.Token));
            // Um dos dois vence; o outro recebe 404. Nunca fica convite E membro ao mesmo tempo.
            Assert.Equal(1, cancelVsAccept.Count(r => r.StatusCode == HttpStatusCode.NoContent));
            Assert.Equal(1, cancelVsAccept.Count(r => r.StatusCode == HttpStatusCode.NotFound));
            Assert.Equal(0, await RowsAsync(factory, id, GroupMemberStatus.Invited));
            foreach (var response in cancelVsAccept)
            {
                response.Dispose();
            }

            var second = await CreateGroupAsync(client, owner, "Outro grupo");
            using var invite2 = await InviteAsync(client, second, owner, other.Email);
            var deleteVsAccept = await Task.WhenAll(
                SendAsync(client, HttpMethod.Delete, $"{GroupsPath}/{second}", owner.Token),
                SendAsync(client, HttpMethod.Post, $"{InvitePath(second)}/accept", other.Token));
            Assert.Equal(HttpStatusCode.NoContent, deleteVsAccept[0].StatusCode);
            Assert.Contains(deleteVsAccept[1].StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.NotFound });
            Assert.Equal((0, 0), await CountsAsync(factory, second));
            foreach (var response in deleteVsAccept)
            {
                response.Dispose();
            }

            // Criador sozinho saindo contra um aceite: ou sai (e o grupo some) ou é recusado por ter novo membro.
            var third = await CreateGroupAsync(client, owner, "Terceiro");
            using var invite3 = await InviteAsync(client, third, owner, other.Email);
            var leaveVsAccept = await Task.WhenAll(
                SendAsync(client, HttpMethod.Post, $"{GroupsPath}/{third}/leave", owner.Token),
                SendAsync(client, HttpMethod.Post, $"{InvitePath(third)}/accept", other.Token));
            var (groups, members) = await CountsAsync(factory, third);
            if (groups == 0)
            {
                Assert.Equal(0, members);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, leaveVsAccept[0].StatusCode);
                Assert.Equal(2, members);
            }

            foreach (var response in leaveVsAccept)
            {
                response.Dispose();
            }
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Invite_search_is_rate_limited_per_user()
    {
        await using var factory = new GroupsTestFactory("2");
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var id = await CreateGroupAsync(client, owner);

            var codes = new List<HttpStatusCode>();
            for (var i = 0; i < 3; i++)
            {
                using var response = await InviteAsync(client, id, owner, "ninguem@example.com");
                codes.Add(response.StatusCode);
            }

            Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], codes);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }
}
