using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Api.Tests.Notifications;
using Fecha11.Modules.Groups.Domain;
using Fecha11.Modules.Notifications.Application;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Groups.GroupsManageTests;
using static Fecha11.Api.Tests.Notifications.NotificationTestSupport;

namespace Fecha11.Api.Tests.Groups;

/// <summary>
/// Notificações de grupo (spec 0024, R12): <c>GroupInvited</c> (convidado) e <c>GroupInviteAccepted</c> (criador),
/// uma por ação, sem aviso em recusa/cancelamento, deduplicadas por (grupo, convidado), atômicas com a mudança e
/// renderizadas em feed, push e e-mail.
/// </summary>
public sealed class GroupNotificationTests
{
    private static string InvitePath(Guid groupId) => $"{GroupsPath}/{groupId}/invitations";

    private static Task<HttpResponseMessage> InviteAsync(HttpClient client, Guid groupId, User owner, string query) =>
        SendAsync(client, HttpMethod.Post, InvitePath(groupId), owner.Token, new { query });

    private static async Task<List<JsonElement>> FeedAsync(HttpClient client, User user)
    {
        using var json = await GetJsonAsync(client, FeedPath, user.Token);
        return json.RootElement.GetProperty("items").EnumerateArray().Select(item => item.Clone()).ToList();
    }

    [Fact]
    public async Task Invite_notifies_only_the_invitee_with_only_the_group_id_and_a_link_to_the_list()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var friend = await UserAsync(factory, client, emails, "friend");
            await SetFullNameAsync(factory, owner.Id, "Ana Souza");
            var id = await CreateGroupAsync(client, owner);

            using var invite = await InviteAsync(client, id, owner, friend.Email);
            Assert.Equal(HttpStatusCode.Created, invite.StatusCode);

            var row = Assert.Single(await ReadForUserAsync(factory, friend.Id, NotificationTypes.GroupInvited));
            Assert.Equal(["actorUserId", "groupId"], row.Payload.Keys.Order().ToArray());
            Assert.Equal(id.ToString(), row.Payload["groupId"]);
            Assert.Equal($"group-invite:{id}:{friend.Id}", row.DedupeKey);
            Assert.Equal(0, await CountAsync(factory, owner.Id));

            var item = Assert.Single(await FeedAsync(client, friend));
            Assert.Equal("Ana S. convidou você para o grupo Turma da Quinta", item.GetProperty("text").GetString());
            Assert.Equal("/grupos", item.GetProperty("link").GetString());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Cancel_decline_and_reinvite_never_notify_the_invitee_twice()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var friend = await UserAsync(factory, client, emails, "friend");
            var id = await CreateGroupAsync(client, owner);

            using var first = await InviteAsync(client, id, owner, friend.Email);
            var row = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("memberId").GetGuid();
            using var cancel = await SendAsync(client, HttpMethod.Delete, $"{InvitePath(id)}/{row}", owner.Token);
            Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
            using var second = await InviteAsync(client, id, owner, friend.Email);
            Assert.Equal(HttpStatusCode.Created, second.StatusCode);
            using var decline = await SendAsync(client, HttpMethod.Post, $"{InvitePath(id)}/decline", friend.Token);
            Assert.Equal(HttpStatusCode.NoContent, decline.StatusCode);
            using var third = await InviteAsync(client, id, owner, friend.Email);
            Assert.Equal(HttpStatusCode.Created, third.StatusCode);

            Assert.Equal(1, await CountAsync(factory, friend.Id, NotificationTypes.GroupInvited));
            // Recusar e cancelar não avisam o criador.
            Assert.Equal(0, await CountAsync(factory, owner.Id));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Accepting_notifies_the_creator_once_with_a_link_to_the_group()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var friend = await UserAsync(factory, client, emails, "friend");
            await SetFullNameAsync(factory, friend.Id, "Bia Lima");
            var id = await CreateGroupAsync(client, owner);
            using var invite = await InviteAsync(client, id, owner, friend.Email);

            using var accept = await SendAsync(client, HttpMethod.Post, $"{InvitePath(id)}/accept", friend.Token);
            Assert.Equal(HttpStatusCode.NoContent, accept.StatusCode);
            using var again = await SendAsync(client, HttpMethod.Post, $"{InvitePath(id)}/accept", friend.Token);
            Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);

            var row = Assert.Single(await ReadForUserAsync(factory, owner.Id, NotificationTypes.GroupInviteAccepted));
            Assert.Equal(id.ToString(), row.Payload["groupId"]);
            var item = Assert.Single(await FeedAsync(client, owner));
            Assert.Equal("Bia L. entrou no grupo Turma da Quinta", item.GetProperty("text").GetString());
            Assert.Equal($"/grupos/{id}", item.GetProperty("link").GetString());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Two_groups_inviting_the_same_person_in_one_unit_of_work_create_two_notifications()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var friend = await UserAsync(factory, client, emails, "friend");

            using (var scope = factory.Services.CreateScope())
            {
                var publisher = scope.ServiceProvider.GetRequiredService<INotificationPublisher>();
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                foreach (var group in new[] { Guid.NewGuid(), Guid.NewGuid() })
                {
                    publisher.Publish(new NotificationRequest(
                        NotificationTypes.GroupInvited,
                        friend.Id,
                        owner.Id,
                        null,
                        null,
                        new Dictionary<string, string> { [NotificationDataKeys.GroupId] = group.ToString() }));
                }

                await db.SaveChangesAsync();
            }

            Assert.Equal(2, await CountAsync(factory, friend.Id, NotificationTypes.GroupInvited));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task A_failing_notification_insert_rolls_back_the_invite_and_the_accept()
    {
        await using var factory = new NotificationTestFactory(faultyPublisher: true);
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var friend = await UserAsync(factory, client, emails, "friend");
            var seeded = await UserAsync(factory, client, emails, "seeded");
            var id = await CreateGroupAsync(client, owner);

            using var invite = await InviteAsync(client, id, owner, friend.Email);
            Assert.Equal(HttpStatusCode.InternalServerError, invite.StatusCode);
            Assert.Equal((1, 1), await CountsAsync(factory, id));

            await SeedMemberAsync(factory, id, seeded.Id, GroupMemberStatus.Invited);
            using var accept = await SendAsync(client, HttpMethod.Post, $"{InvitePath(id)}/accept", seeded.Token);
            Assert.Equal(HttpStatusCode.InternalServerError, accept.StatusCode);
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
            var stillInvited = await db.Set<GroupMember>().SingleAsync(m => m.GroupId == id && m.UserId == seeded.Id);
            Assert.Equal(GroupMemberStatus.Invited, stillInvited.Status);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    private static Notification Build(Guid userId, string type, Guid groupId) => new()
    {
        Id = Guid.NewGuid(),
        UserId = userId,
        Type = type,
        PayloadJson = JsonSerializer.Serialize(new Dictionary<string, string> { [NotificationDataKeys.GroupId] = groupId.ToString() }),
        CreatedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task Push_and_email_render_groups_encode_the_name_and_fall_back_when_the_group_is_gone()
    {
        await using var factory = new NotificationTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var owner = await UserAsync(factory, client, emails, "owner");
            var id = await CreateGroupAsync(client, owner, "<b>Turma</b> & Cia");
            var gone = Guid.NewGuid();

            using var scope = factory.Services.CreateScope();
            var feed = scope.ServiceProvider.GetRequiredService<NotificationRenderer>();
            var push = scope.ServiceProvider.GetRequiredService<NotificationPushRenderer>();
            var email = scope.ServiceProvider.GetRequiredService<NotificationEmailRenderer>();
            var baseUrl = scope.ServiceProvider.GetRequiredService<Fecha11.Modules.Notifications.Infrastructure.EmailSending.NotificationEmailOptions>().FrontendBaseUrl;
            List<Notification> items =
            [
                Build(owner.Id, NotificationTypes.GroupInvited, id),
                Build(owner.Id, NotificationTypes.GroupInviteAccepted, id),
                Build(owner.Id, NotificationTypes.GroupInvited, gone),
                Build(owner.Id, NotificationTypes.GroupInviteAccepted, gone),
            ];

            var pushes = await push.RenderAsync(items, CancellationToken.None);
            Assert.Equal(("Convite de grupo", "Você foi convidado para o grupo <b>Turma</b> & Cia."), (pushes[0]!.Title, pushes[0]!.Body));
            Assert.Equal("Alguém aceitou seu convite para o grupo <b>Turma</b> & Cia.", pushes[1]!.Body);
            Assert.Equal("Você foi convidado para o grupo um grupo.", pushes[2]!.Body);
            Assert.Equal("/grupos", pushes[0]!.Url);
            Assert.Equal($"/grupos/{id}", pushes[1]!.Url);
            Assert.Equal("/grupos", pushes[3]!.Url);

            var rendered = await feed.RenderAsync(items, CancellationToken.None);
            Assert.Equal("um grupo", rendered[2].Text.Split("grupo ", 2)[1]);

            var emailsOut = await email.RenderAsync(items, CancellationToken.None);
            Assert.Contains("&lt;b&gt;Turma&lt;/b&gt;", emailsOut[0]!.HtmlBody);
            Assert.DoesNotContain("<b>Turma</b>", emailsOut[0]!.HtmlBody);
            Assert.Contains($"{baseUrl}/grupos", emailsOut[0]!.TextBody);
            Assert.Contains("Ver convite", emailsOut[0]!.TextBody);
            Assert.Contains($"{baseUrl}/grupos/{id}", emailsOut[1]!.TextBody);
            Assert.DoesNotContain("partida", emailsOut[0]!.TextBody);
            Assert.StartsWith("Convite para o grupo", emailsOut[2]!.Subject);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }
}
