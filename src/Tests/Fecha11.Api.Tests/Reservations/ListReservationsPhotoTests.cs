using System.Text.Json;
using Fecha11.Modules.Reservations.Domain;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.ListReservationsTestSupport;
using static Fecha11.Api.Tests.Users.UserPhotoLookupTests;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>Foto do solicitante na lista do organizador (spec 0034, R10).</summary>
public sealed class ListReservationsPhotoTests
{
    [Fact]
    public async Task Organizer_sees_the_photo_url_of_each_requester_and_null_for_those_without_photo()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var orgEmail = UniqueEmail("lrp-org");
        var withEmail = UniqueEmail("lrp-with");
        var withoutEmail = UniqueEmail("lrp-without");

        try
        {
            var (orgId, orgToken) = await CreateVerifiedUserAsync(factory, client, orgEmail);
            var (withId, _) = await CreateVerifiedUserAsync(factory, client, withEmail);
            var (withoutId, _) = await CreateVerifiedUserAsync(factory, client, withoutEmail);
            var fixture = await InsertOccurrenceAsync(factory, orgId, totalCapacity: 10);
            await AddReservationAsync(factory, fixture.OccurrenceId, withId, MatchReservationStatus.Pending);
            await Task.Delay(20);
            await AddReservationAsync(factory, fixture.OccurrenceId, withoutId, MatchReservationStatus.Pending);
            var key = $"avatars/{Guid.NewGuid()}.jpg";
            await SetPhotoKeyAsync(factory, withId, key);

            var (status, raw) = await GetListAsync(client, fixture.MatchId, fixture.OccurrenceId, null, orgToken);

            Assert.Equal(System.Net.HttpStatusCode.OK, status);
            using var json = JsonDocument.Parse(raw);
            var items = json.RootElement.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(2, items.Count);
            var photos = items.Select(i => i.GetProperty("photoUrl")).ToList();
            Assert.EndsWith("/" + key, photos.Single(p => p.ValueKind == JsonValueKind.String).GetString());
            Assert.Single(photos, p => p.ValueKind == JsonValueKind.Null);
            Assert.DoesNotContain(withId.ToString(), raw);
        }
        finally
        {
            await CleanupAsync(factory, orgEmail);
            await CleanupAsync(factory, withEmail);
            await CleanupAsync(factory, withoutEmail);
        }
    }
}
