using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Groups.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Groups;

/// <summary>Fábrica de teste dos grupos (spec 0024): Development, sem Hangfire.</summary>
internal sealed class GroupsTestFactory(string invitesPermitLimit = "1000", string matchInvitesPermitLimit = "1000") : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);
        builder.UseSetting("RateLimiting:GroupInvites:PermitLimit", invitesPermitLimit);
        builder.UseSetting("RateLimiting:GroupMatchInvites:PermitLimit", matchInvitesPermitLimit);
    }
}

/// <summary>
/// Criar, listar, ver, excluir, sair e remover membro de grupos (spec 0024, ADR 0028): R1, R5–R10, limites,
/// permissões (404 antes de 403) e privacidade da resposta. Os membros extras entram por seed (os convites são
/// da fatia seguinte).
/// </summary>
public sealed class GroupsManageTests
{
    private const string Prefix = "groups";
    internal const string GroupsPath = "/api/v1/groups";

    internal sealed record User(Guid Id, string Token, string Email);

    internal static async Task<User> UserAsync(WebApplicationFactory<Program> factory, HttpClient client, List<string> emails, string name)
    {
        var email = UniqueEmail($"{Prefix}-{name}");
        emails.Add(email);
        var (id, token) = await MatchCreationTests.CreateVerifiedUserAsync(factory, client, email);
        return new User(id, token, email);
    }

    internal static Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, string? token, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return client.SendAsync(request);
    }

    internal static async Task<Guid> CreateGroupAsync(HttpClient client, User owner, string name = "Turma da Quinta")
    {
        using var response = await SendAsync(client, HttpMethod.Post, GroupsPath, owner.Token, new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    internal static async Task<JsonElement> DetailAsync(HttpClient client, Guid groupId, User user)
    {
        using var response = await SendAsync(client, HttpMethod.Get, $"{GroupsPath}/{groupId}", user.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    internal static async Task<string?> ProblemTypeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.TryGetProperty("type", out var type) ? type.GetString() : null;
    }

    internal static async Task<Guid> SeedMemberAsync(WebApplicationFactory<Program> factory, Guid groupId, Guid userId, GroupMemberStatus status)
    {
        var member = new GroupMember
        {
            Id = Guid.NewGuid(),
            GroupId = groupId,
            UserId = userId,
            Role = GroupMemberRole.Member,
            Status = status,
            InvitedAt = DateTimeOffset.UtcNow,
            JoinedAt = status == GroupMemberStatus.Member ? DateTimeOffset.UtcNow : null,
        };
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<GroupMember>().Add(member);
        await db.SaveChangesAsync();
        return member.Id;
    }

    internal static async Task<(int Groups, int Members)> CountsAsync(WebApplicationFactory<Program> factory, Guid groupId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return (
            await db.Set<Group>().CountAsync(g => g.Id == groupId),
            await db.Set<GroupMember>().CountAsync(m => m.GroupId == groupId));
    }

    internal static async Task CleanAsync(WebApplicationFactory<Program> factory, List<string> emails)
    {
        foreach (var email in emails)
        {
            await MatchCreationTests.CleanupAsync(factory, email);
        }
    }

    [Fact]
    public async Task Creating_a_group_makes_the_creator_its_first_member_and_lists_it()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var id = await CreateGroupAsync(client, owner, "  Turma   da   Quinta ");

            var detail = await DetailAsync(client, id, owner);
            Assert.Equal("Turma da Quinta", detail.GetProperty("name").GetString());
            Assert.True(detail.GetProperty("isCreator").GetBoolean());
            var member = Assert.Single(detail.GetProperty("members").EnumerateArray());
            Assert.Equal("Creator", member.GetProperty("role").GetString());
            Assert.True(member.GetProperty("isMe").GetBoolean());
            Assert.Empty(detail.GetProperty("invitations").EnumerateArray());

            using var list = await SendAsync(client, HttpMethod.Get, GroupsPath, owner.Token);
            var items = (await list.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray().ToList();
            var item = Assert.Single(items);
            Assert.Equal(id, item.GetProperty("id").GetGuid());
            Assert.Equal(1, item.GetProperty("memberCount").GetInt32());
            Assert.True(item.GetProperty("isCreator").GetBoolean());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" a ")]
    [InlineData("tab\tname")]
    public async Task Invalid_names_are_rejected_with_400(string? name)
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "name");
            using var response = await SendAsync(client, HttpMethod.Post, GroupsPath, owner.Token, new { name });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("https://fecha11.app/errors/invalid-group", await ProblemTypeAsync(response));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Name_length_boundaries_are_2_to_60()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "len");
            await CreateGroupAsync(client, owner, "ab");
            await CreateGroupAsync(client, owner, new string('x', 60));
            using var tooLong = await SendAsync(client, HttpMethod.Post, GroupsPath, owner.Token, new { name = new string('x', 61) });
            Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Creator_is_limited_to_10_groups_and_deleting_one_frees_a_slot()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "limit");
            var first = Guid.Empty;
            for (var i = 0; i < 10; i++)
            {
                var id = await CreateGroupAsync(client, owner, $"Grupo {i}");
                first = first == Guid.Empty ? id : first;
            }

            using var eleventh = await SendAsync(client, HttpMethod.Post, GroupsPath, owner.Token, new { name = "Grupo 11" });
            Assert.Equal(HttpStatusCode.Conflict, eleventh.StatusCode);
            Assert.Equal("https://fecha11.app/errors/group-limit-reached", await ProblemTypeAsync(eleventh));

            using var delete = await SendAsync(client, HttpMethod.Delete, $"{GroupsPath}/{first}", owner.Token);
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
            await CreateGroupAsync(client, owner, "Grupo 11");
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Parallel_creations_never_exceed_10_groups()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "par");
            for (var i = 0; i < 9; i++)
            {
                await CreateGroupAsync(client, owner, $"Grupo {i}");
            }

            var statuses = await Task.WhenAll(Enumerable.Range(0, 6).Select(async i =>
            {
                using var response = await SendAsync(client, HttpMethod.Post, GroupsPath, owner.Token, new { name = $"Corrida {i}" });
                return response.StatusCode;
            }));

            Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.Created));
            Assert.Equal(5, statuses.Count(s => s == HttpStatusCode.Conflict));
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            Assert.Equal(10, await db.Set<Group>().CountAsync(g => g.CreatorId == owner.Id));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Non_member_invited_and_unknown_get_the_same_404_and_the_json_hides_user_ids()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var member = await UserAsync(factory, client, emails, "member");
            var invited = await UserAsync(factory, client, emails, "invited");
            var stranger = await UserAsync(factory, client, emails, "stranger");
            var id = await CreateGroupAsync(client, owner);
            await SeedMemberAsync(factory, id, member.Id, GroupMemberStatus.Member);
            await SeedMemberAsync(factory, id, invited.Id, GroupMemberStatus.Invited);

            foreach (var outsider in new[] { stranger, invited })
            {
                using var response = await SendAsync(client, HttpMethod.Get, $"{GroupsPath}/{id}", outsider.Token);
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Equal("https://fecha11.app/errors/group-not-found", await ProblemTypeAsync(response));
            }

            using var unknown = await SendAsync(client, HttpMethod.Get, $"{GroupsPath}/{Guid.NewGuid()}", stranger.Token);
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

            using var asOwner = await SendAsync(client, HttpMethod.Get, $"{GroupsPath}/{id}", owner.Token);
            var raw = await asOwner.Content.ReadAsStringAsync();
            Assert.DoesNotContain(owner.Id.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(member.Id.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(invited.Id.ToString(), raw, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("@", raw);
            var detail = JsonDocument.Parse(raw).RootElement;
            Assert.Equal(2, detail.GetProperty("members").GetArrayLength());
            Assert.Single(detail.GetProperty("invitations").EnumerateArray());

            // Membro comum vê os membros, mas não os convites pendentes; o convidado não vê o grupo na lista.
            var asMember = await DetailAsync(client, id, member);
            Assert.False(asMember.GetProperty("isCreator").GetBoolean());
            Assert.Empty(asMember.GetProperty("invitations").EnumerateArray());
            using var invitedList = await SendAsync(client, HttpMethod.Get, GroupsPath, invited.Token);
            Assert.Empty((await invitedList.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items").EnumerateArray());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task A_member_can_leave_and_loses_access()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var member = await UserAsync(factory, client, emails, "member");
            var id = await CreateGroupAsync(client, owner);
            await SeedMemberAsync(factory, id, member.Id, GroupMemberStatus.Member);

            using var leave = await SendAsync(client, HttpMethod.Post, $"{GroupsPath}/{id}/leave", member.Token);
            Assert.Equal(HttpStatusCode.NoContent, leave.StatusCode);

            using var after = await SendAsync(client, HttpMethod.Get, $"{GroupsPath}/{id}", member.Token);
            Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
            using var again = await SendAsync(client, HttpMethod.Post, $"{GroupsPath}/{id}/leave", member.Token);
            Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
            Assert.Single((await DetailAsync(client, id, owner)).GetProperty("members").EnumerateArray());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Creator_cannot_leave_with_other_members_but_alone_leaving_deletes_the_group()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var member = await UserAsync(factory, client, emails, "member");
            var id = await CreateGroupAsync(client, owner);
            var memberRow = await SeedMemberAsync(factory, id, member.Id, GroupMemberStatus.Member);

            using var refused = await SendAsync(client, HttpMethod.Post, $"{GroupsPath}/{id}/leave", owner.Token);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("https://fecha11.app/errors/creator-cannot-leave", await ProblemTypeAsync(refused));
            Assert.Equal((1, 2), await CountsAsync(factory, id));

            using var remove = await SendAsync(client, HttpMethod.Delete, $"{GroupsPath}/{id}/members/{memberRow}", owner.Token);
            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

            // Convites pendentes não seguram o criador: somem junto com o grupo.
            var invited = await UserAsync(factory, client, emails, "invited");
            await SeedMemberAsync(factory, id, invited.Id, GroupMemberStatus.Invited);
            using var leave = await SendAsync(client, HttpMethod.Post, $"{GroupsPath}/{id}/leave", owner.Token);
            Assert.Equal(HttpStatusCode.NoContent, leave.StatusCode);
            Assert.Equal((0, 0), await CountsAsync(factory, id));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Only_the_creator_removes_members_and_never_themselves()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var member = await UserAsync(factory, client, emails, "member");
            var other = await UserAsync(factory, client, emails, "other");
            var invited = await UserAsync(factory, client, emails, "invited");
            var stranger = await UserAsync(factory, client, emails, "stranger");
            var id = await CreateGroupAsync(client, owner);
            var memberRow = await SeedMemberAsync(factory, id, member.Id, GroupMemberStatus.Member);
            var otherRow = await SeedMemberAsync(factory, id, other.Id, GroupMemberStatus.Member);
            var invitedRow = await SeedMemberAsync(factory, id, invited.Id, GroupMemberStatus.Invited);
            var ownerRow = (await DetailAsync(client, id, owner)).GetProperty("members").EnumerateArray()
                .Single(m => m.GetProperty("isMe").GetBoolean()).GetProperty("memberId").GetGuid();

            using var byMember = await SendAsync(client, HttpMethod.Delete, $"{GroupsPath}/{id}/members/{otherRow}", member.Token);
            Assert.Equal(HttpStatusCode.Forbidden, byMember.StatusCode);
            Assert.Equal("https://fecha11.app/errors/not-group-creator", await ProblemTypeAsync(byMember));

            using var byStranger = await SendAsync(client, HttpMethod.Delete, $"{GroupsPath}/{id}/members/{otherRow}", stranger.Token);
            Assert.Equal(HttpStatusCode.NotFound, byStranger.StatusCode);

            using var self = await SendAsync(client, HttpMethod.Delete, $"{GroupsPath}/{id}/members/{ownerRow}", owner.Token);
            Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);

            // Convite pendente não é "membro" na rota de membros; id desconhecido idem.
            foreach (var target in new[] { invitedRow, Guid.NewGuid() })
            {
                using var notMember = await SendAsync(client, HttpMethod.Delete, $"{GroupsPath}/{id}/members/{target}", owner.Token);
                Assert.Equal(HttpStatusCode.NotFound, notMember.StatusCode);
                Assert.Equal("https://fecha11.app/errors/member-not-found", await ProblemTypeAsync(notMember));
            }

            using var ok = await SendAsync(client, HttpMethod.Delete, $"{GroupsPath}/{id}/members/{memberRow}", owner.Token);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
            using var lost = await SendAsync(client, HttpMethod.Get, $"{GroupsPath}/{id}", member.Token);
            Assert.Equal(HttpStatusCode.NotFound, lost.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Only_the_creator_deletes_the_group_and_all_associations_go_with_it()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var member = await UserAsync(factory, client, emails, "member");
            var invited = await UserAsync(factory, client, emails, "invited");
            var stranger = await UserAsync(factory, client, emails, "stranger");
            var id = await CreateGroupAsync(client, owner);
            await SeedMemberAsync(factory, id, member.Id, GroupMemberStatus.Member);
            await SeedMemberAsync(factory, id, invited.Id, GroupMemberStatus.Invited);

            using var byMember = await SendAsync(client, HttpMethod.Delete, $"{GroupsPath}/{id}", member.Token);
            Assert.Equal(HttpStatusCode.Forbidden, byMember.StatusCode);
            using var byStranger = await SendAsync(client, HttpMethod.Delete, $"{GroupsPath}/{id}", stranger.Token);
            Assert.Equal(HttpStatusCode.NotFound, byStranger.StatusCode);
            Assert.Equal((1, 3), await CountsAsync(factory, id));

            using var ok = await SendAsync(client, HttpMethod.Delete, $"{GroupsPath}/{id}", owner.Token);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
            Assert.Equal((0, 0), await CountsAsync(factory, id));

            using var gone = await SendAsync(client, HttpMethod.Get, $"{GroupsPath}/{id}", owner.Token);
            Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Anonymous_gets_401_and_unverified_user_gets_403()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        var unverified = UniqueEmail($"{Prefix}-unv");
        emails.Add(unverified);
        try
        {
            using var anonymous = await SendAsync(client, HttpMethod.Get, GroupsPath, null);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            var unverifiedId = await MatchCreationTests.RegisterAsync(client, unverified);
            var token = MatchCreationTests.SignAccessToken(unverifiedId, DefaultTestJwtSigningKey);
            using var forbidden = await SendAsync(client, HttpMethod.Post, GroupsPath, token, new { name = "Turma" });
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }
}
