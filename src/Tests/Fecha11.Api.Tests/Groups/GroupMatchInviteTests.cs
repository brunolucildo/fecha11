using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Groups.GroupsManageTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Notifications.NotificationTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;
using Fecha11.Api.Tests.Reservations;

namespace Fecha11.Api.Tests.Groups;

/// <summary>
/// Convite de grupo a uma partida (spec 0025, ADR 0029): <c>POST /api/v1/matches/{id}/group-invites</c>. Convite
/// completo e parcial por capacidade/elegibilidade, modo manual, ordem das checagens (404/403/404/409), privacidade
/// do resultado, reconvite e notificações.
/// </summary>
public sealed class GroupMatchInviteTests
{
    private static string InvitePath(Guid matchId) => $"/api/v1/matches/{matchId}/group-invites";

    private static Task<HttpResponseMessage> InviteAsync(HttpClient client, Guid matchId, string? token, Guid? groupId) =>
        SendAsync(client, HttpMethod.Post, InvitePath(matchId), token, groupId is null ? new { } : new { groupId });

    private sealed record Setup(User Owner, Guid GroupId, List<User> Members);

    /// <summary>Organizador cria o grupo e <paramref name="memberCount"/> amigos entram (seed, já confirmados).</summary>
    private static async Task<Setup> GroupAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        List<string> emails,
        int memberCount)
    {
        var owner = await UserAsync(factory, client, emails, "owner");
        var groupId = await CreateGroupAsync(client, owner);
        var members = new List<User>();
        for (var index = 0; index < memberCount; index++)
        {
            var friend = await UserAsync(factory, client, emails, $"friend{index}");
            await SeedMemberAsync(factory, groupId, friend.Id, Fecha11.Modules.Groups.Domain.GroupMemberStatus.Member);
            members.Add(friend);
        }

        return new Setup(owner, groupId, members);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone();
    }

    private static async Task SetUnverifiedAsync(WebApplicationFactory<Program> factory, Guid userId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Users.Where(user => user.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailConfirmed, false));
    }

    [Fact]
    public async Task Automatic_match_confirms_every_member_and_notifies_only_them()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var setup = await GroupAsync(factory, client, emails, 3);
            var fixture = await InsertOccurrenceAsync(factory, setup.Owner.Id, totalCapacity: 10, MatchApprovalMode.Automatic);

            var body = await ReadAsync(await InviteAsync(client, fixture.MatchId, setup.Owner.Token, setup.GroupId));

            Assert.Equal(3, body.GetProperty("invited").GetArrayLength());
            Assert.Empty(body.GetProperty("notInvited").EnumerateArray());
            Assert.All(body.GetProperty("invited").EnumerateArray(), item => Assert.Equal("Confirmed", item.GetProperty("status").GetString()));
            Assert.Equal(4, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);

            var raw = body.GetRawText();
            foreach (var member in setup.Members)
            {
                Assert.DoesNotContain(member.Id.ToString(), raw);
                Assert.DoesNotContain(member.Email, raw);
                var row = Assert.Single(await ReadForUserAsync(factory, member.Id));
                Assert.Equal(NotificationTypes.MatchGroupInvited, row.Type);
                Assert.Equal("Confirmed", row.Payload["reservationStatus"]);
                Assert.Equal(setup.Owner.Id.ToString(), row.Payload["actorUserId"]);
                Assert.Equal(fixture.OccurrenceId.ToString(), row.Payload["occurrenceId"]);
            }

            Assert.Equal(0, await CountAsync(factory, setup.Owner.Id));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Manual_match_creates_pending_reservations_without_consuming_seats_or_notifying_the_organizer()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var setup = await GroupAsync(factory, client, emails, 2);
            var fixture = await InsertOccurrenceAsync(factory, setup.Owner.Id, totalCapacity: 10, MatchApprovalMode.Manual);

            var body = await ReadAsync(await InviteAsync(client, fixture.MatchId, setup.Owner.Token, setup.GroupId));

            Assert.All(body.GetProperty("invited").EnumerateArray(), item => Assert.Equal("Pending", item.GetProperty("status").GetString()));
            Assert.Equal(2, body.GetProperty("invited").GetArrayLength());
            Assert.Equal(1, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
            Assert.Equal(0, await CountAsync(factory, setup.Owner.Id));
            Assert.All(setup.Members, member => Assert.Equal("Pending", Assert.Single(ReadForUserAsync(factory, member.Id).Result).Payload["reservationStatus"]));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Members_beyond_capacity_are_refused_individually_and_the_rest_are_invited()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var setup = await GroupAsync(factory, client, emails, 4);
            var fixture = await InsertOccurrenceAsync(factory, setup.Owner.Id, totalCapacity: 3, MatchApprovalMode.Automatic);

            var body = await ReadAsync(await InviteAsync(client, fixture.MatchId, setup.Owner.Token, setup.GroupId));

            Assert.Equal(2, body.GetProperty("invited").GetArrayLength());
            var refused = body.GetProperty("notInvited").EnumerateArray().ToList();
            Assert.Equal(2, refused.Count);
            Assert.All(refused, item => Assert.Equal("occurrence-full", item.GetProperty("reason").GetString()));
            Assert.Equal(3, (await AssertInvariantAsync(factory, fixture.OccurrenceId)).ConfirmedCount);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Age_missing_birthdate_and_unverified_members_all_report_the_same_generic_reason()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var setup = await GroupAsync(factory, client, emails, 4);
            var fixture = await InsertOccurrenceAsync(factory, setup.Owner.Id, totalCapacity: 10, MatchApprovalMode.Automatic, WaitlistTestSupport.AgeMin, WaitlistTestSupport.AgeMax);
            await Fecha11.Api.Tests.Matches.ReservationTestSupport.SetBirthDateAsync(factory, setup.Members[0].Id, WaitlistTestSupportDates.Eligible);
            await Fecha11.Api.Tests.Matches.ReservationTestSupport.SetBirthDateAsync(factory, setup.Members[1].Id, WaitlistTestSupportDates.TooYoung);
            // Members[2]: sem data de nascimento. Members[3]: elegível por idade, mas e-mail não verificado.
            await Fecha11.Api.Tests.Matches.ReservationTestSupport.SetBirthDateAsync(factory, setup.Members[3].Id, WaitlistTestSupportDates.Eligible);
            await SetUnverifiedAsync(factory, setup.Members[3].Id);

            var body = await ReadAsync(await InviteAsync(client, fixture.MatchId, setup.Owner.Token, setup.GroupId));

            Assert.Single(body.GetProperty("invited").EnumerateArray());
            var refused = body.GetProperty("notInvited").EnumerateArray().ToList();
            Assert.Equal(3, refused.Count);
            Assert.All(refused, item => Assert.Equal("not-eligible", item.GetProperty("reason").GetString()));
            Assert.DoesNotContain("age", body.GetRawText(), StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("birth", body.GetRawText(), StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Already_reserved_waitlisted_and_self_cancelled_members_are_skipped_and_resending_is_safe()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var setup = await GroupAsync(factory, client, emails, 4);
            var fixture = await InsertOccurrenceAsync(factory, setup.Owner.Id, totalCapacity: 10, MatchApprovalMode.Manual);
            await AddReservationAsync(factory, fixture.OccurrenceId, setup.Members[0].Id, MatchReservationStatus.Pending);
            await AddReservationAsync(factory, fixture.OccurrenceId, setup.Members[1].Id, MatchReservationStatus.Waitlisted);
            await AddReservationAsync(factory, fixture.OccurrenceId, setup.Members[2].Id, MatchReservationStatus.Cancelled);

            var first = await ReadAsync(await InviteAsync(client, fixture.MatchId, setup.Owner.Token, setup.GroupId));

            Assert.Single(first.GetProperty("invited").EnumerateArray());
            var reasons = first.GetProperty("notInvited").EnumerateArray().Select(item => item.GetProperty("reason").GetString()).Order().ToArray();
            Assert.Equal(["already-reserved", "already-waitlisted", "declined"], reasons);
            // O membro que cancelou continua sem reserva ativa.
            Assert.Equal(MatchReservationStatus.Cancelled, Assert.Single(await ReadUserStatusesAsync(factory, fixture.OccurrenceId, setup.Members[2].Id)));

            var second = await ReadAsync(await InviteAsync(client, fixture.MatchId, setup.Owner.Token, setup.GroupId));
            Assert.Empty(second.GetProperty("invited").EnumerateArray());
            Assert.Equal(4, second.GetProperty("notInvited").GetArrayLength());
            Assert.Equal(1, await CountAsync(factory, setup.Members[3].Id, NotificationTypes.MatchGroupInvited));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Full_next_occurrence_does_not_fall_through_to_the_following_date()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var setup = await GroupAsync(factory, client, emails, 2);
            var fixture = await InsertOccurrenceAsync(factory, setup.Owner.Id, totalCapacity: 1, MatchApprovalMode.Automatic);
            Guid later;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
                var first = await db.Set<MatchOccurrence>().AsNoTracking().SingleAsync(o => o.Id == fixture.OccurrenceId);
                var next = new MatchOccurrence
                {
                    Id = Guid.NewGuid(),
                    MatchId = first.MatchId,
                    StartsAt = first.StartsAt.AddDays(7),
                    EndsAt = first.EndsAt.AddDays(7),
                    TotalCapacity = 10,
                    MinimumPlayers = 1,
                    ConfirmedCount = 0,
                    Status = MatchOccurrenceStatus.Active,
                };
                db.Set<MatchOccurrence>().Add(next);
                await db.SaveChangesAsync();
                later = next.Id;
            }

            var body = await ReadAsync(await InviteAsync(client, fixture.MatchId, setup.Owner.Token, setup.GroupId));

            Assert.Empty(body.GetProperty("invited").EnumerateArray());
            Assert.All(body.GetProperty("notInvited").EnumerateArray(), item => Assert.Equal("occurrence-full", item.GetProperty("reason").GetString()));
            Assert.Empty(await ReadUserStatusesAsync(factory, later, setup.Members[0].Id));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Permission_checks_run_in_order_match_then_organizer_then_group_then_open_occurrence()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var setup = await GroupAsync(factory, client, emails, 1);
            var outsider = await UserAsync(factory, client, emails, "outsider");
            var fixture = await InsertOccurrenceAsync(factory, setup.Owner.Id, totalCapacity: 10, MatchApprovalMode.Automatic);

            // Não organizador, mesmo sendo membro do grupo e mesmo com groupId inexistente: sempre 403.
            using var notOrganizer = await InviteAsync(client, fixture.MatchId, setup.Members[0].Token, setup.GroupId);
            Assert.Equal(HttpStatusCode.Forbidden, notOrganizer.StatusCode);
            Assert.Equal("https://fecha11.app/errors/not-organizer", await ProblemTypeAsync(notOrganizer));
            using var probing = await InviteAsync(client, fixture.MatchId, outsider.Token, Guid.NewGuid());
            Assert.Equal(HttpStatusCode.Forbidden, probing.StatusCode);

            using var unknownMatch = await InviteAsync(client, Guid.NewGuid(), setup.Owner.Token, setup.GroupId);
            Assert.Equal(HttpStatusCode.NotFound, unknownMatch.StatusCode);
            Assert.Equal(MatchNotFoundType, await ProblemTypeAsync(unknownMatch));

            // Organizador que não é membro do grupo e grupo inexistente respondem igual.
            var othersGroup = await CreateGroupAsync(client, outsider);
            using var notMember = await InviteAsync(client, fixture.MatchId, setup.Owner.Token, othersGroup);
            using var unknownGroup = await InviteAsync(client, fixture.MatchId, setup.Owner.Token, Guid.NewGuid());
            Assert.Equal(HttpStatusCode.NotFound, notMember.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, unknownGroup.StatusCode);
            Assert.Equal("https://fecha11.app/errors/group-not-found", await ProblemTypeAsync(notMember));
            Assert.Equal("https://fecha11.app/errors/group-not-found", await ProblemTypeAsync(unknownGroup));

            using var noGroup = await InviteAsync(client, fixture.MatchId, setup.Owner.Token, null);
            Assert.Equal(HttpStatusCode.BadRequest, noGroup.StatusCode);

            using var anonymous = await InviteAsync(client, fixture.MatchId, null, setup.GroupId);
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

            var closed = await InsertOccurrenceAsync(factory, setup.Owner.Id, totalCapacity: 10, MatchApprovalMode.Automatic, startsAt: DateTimeOffset.UtcNow.AddHours(-5));
            using var noOpen = await InviteAsync(client, closed.MatchId, setup.Owner.Token, setup.GroupId);
            Assert.Equal(HttpStatusCode.Conflict, noOpen.StatusCode);
            Assert.Equal("https://fecha11.app/errors/no-open-occurrence", await ProblemTypeAsync(noOpen));

            Assert.Empty(await ReadForUserAsync(factory, setup.Members[0].Id));
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Concurrent_group_invites_never_oversell_or_duplicate()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var setup = await GroupAsync(factory, client, emails, 6);
            var fixture = await InsertOccurrenceAsync(factory, setup.Owner.Id, totalCapacity: 4, MatchApprovalMode.Automatic);

            var responses = await Task.WhenAll(Enumerable.Range(0, 3)
                .Select(_ => InviteAsync(client, fixture.MatchId, setup.Owner.Token, setup.GroupId)));
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(4, state.ConfirmedCount);
            foreach (var member in setup.Members)
            {
                Assert.True((await ReadUserStatusesAsync(factory, fixture.OccurrenceId, member.Id)).Count <= 1);
                Assert.True(await CountAsync(factory, member.Id, NotificationTypes.MatchGroupInvited) <= 1);
            }
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Rate_limit_applies_per_user()
    {
        await using var factory = new GroupsTestFactory(matchInvitesPermitLimit: "2");
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var setup = await GroupAsync(factory, client, emails, 1);
            var fixture = await InsertOccurrenceAsync(factory, setup.Owner.Id, totalCapacity: 10, MatchApprovalMode.Automatic);

            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var ok = await InviteAsync(client, fixture.MatchId, setup.Owner.Token, setup.GroupId);
                Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            }

            using var limited = await InviteAsync(client, fixture.MatchId, setup.Owner.Token, setup.GroupId);
            Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }

    [Fact]
    public async Task Notification_is_rendered_for_feed_push_and_email_with_pending_and_confirmed_texts()
    {
        await using var factory = new GroupsTestFactory();
        using var client = factory.CreateClient();
        var emails = new List<string>();
        try
        {
            var setup = await GroupAsync(factory, client, emails, 1);
            await SetFullNameAsync(factory, setup.Owner.Id, "Ana Souza");
            var auto = await InsertOccurrenceAsync(factory, setup.Owner.Id, totalCapacity: 10, MatchApprovalMode.Automatic);
            await SetMatchNameAsync(factory, auto.MatchId, "Pelada de Quinta");

            using var invite = await InviteAsync(client, auto.MatchId, setup.Owner.Token, setup.GroupId);
            Assert.Equal(HttpStatusCode.OK, invite.StatusCode);

            using var feed = await GetJsonAsync(client, FeedPath, setup.Members[0].Token);
            var item = Assert.Single(feed.RootElement.GetProperty("items").EnumerateArray());
            Assert.Equal("Ana S. convidou você para Pelada de Quinta: sua vaga está confirmada", item.GetProperty("text").GetString());
            Assert.Equal($"/matches/{auto.MatchId}?occurrenceId={auto.OccurrenceId}", item.GetProperty("link").GetString());
        }
        finally
        {
            await CleanAsync(factory, emails);
        }
    }
}

internal static class WaitlistTestSupportDates
{
    internal static readonly DateOnly Eligible = new(1996, 6, 15);
    internal static readonly DateOnly TooYoung = new(2016, 6, 15);
}
