using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Tests.Matches;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.CancelRemoveTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>
/// Spec 0011, fatia 2 (R12): a vaga liberada por cancelamento ou remoção aparece
/// em <c>availableSlots</c> na listagem (<c>GET /api/v1/matches</c>) e nos
/// detalhes, imediatamente. Dia único por teste (<c>startsOnDate</c>) para não
/// colidir com outras fixtures.
/// </summary>
public sealed class ReservationSlotsAfterCancelRemoveTests
{
    [Fact]
    public async Task Cancel_of_confirmed_raises_available_slots_in_listing_and_details()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("slots-cancel-org");
        var playerEmail = UniqueEmail("slots-cancel-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var day = UniqueDay();
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(
                factory, organizerId, totalCapacity: 3, startsAt: StartOn(day));
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            Assert.Equal(1, await ListSlotsAsync(client, organizerToken, day, fixture.OccurrenceId));
            Assert.Equal(1, await DetailsSlotsAsync(client, organizerToken, fixture.MatchId));

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "cancel", fixture.MatchId, fixture.OccurrenceId, reservationId, playerToken));
            Assert.Equal(HttpStatusCode.OK, outcome.Status);

            Assert.Equal(2, await ListSlotsAsync(client, organizerToken, day, fixture.OccurrenceId));
            Assert.Equal(2, await DetailsSlotsAsync(client, organizerToken, fixture.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Remove_of_confirmed_raises_available_slots_in_listing_and_details()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("slots-remove-org");
        var playerEmail = UniqueEmail("slots-remove-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var day = UniqueDay();
            var fixture = await ReservationTestSupport.InsertOccurrenceAsync(
                factory, organizerId, totalCapacity: 3, startsAt: StartOn(day));
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Confirmed);

            Assert.Equal(1, await ListSlotsAsync(client, organizerToken, day, fixture.OccurrenceId));

            var outcome = await ReadReviewOutcomeAsync(await PostReviewAsync(client, "remove", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken));
            Assert.Equal(HttpStatusCode.OK, outcome.Status);
            Assert.Equal("Removed", outcome.ReservationStatus);

            Assert.Equal(2, await ListSlotsAsync(client, organizerToken, day, fixture.OccurrenceId));
            Assert.Equal(2, await DetailsSlotsAsync(client, organizerToken, fixture.MatchId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    /// <summary>Dia futuro distante, único por chamada (faixa de 900 dias após 800).</summary>
    private static DateOnly UniqueDay() =>
        DateOnly.FromDateTime(DateTime.UtcNow).AddDays(800 + Random.Shared.Next(0, 900));

    private static DateTimeOffset StartOn(DateOnly day) => new(day.ToDateTime(new TimeOnly(20, 0)), TimeSpan.Zero);

    private static async Task<int?> ListSlotsAsync(HttpClient client, string token, DateOnly day, Guid occurrenceId)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"{MatchesPath}?startsOnDate={day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}&pageSize=100");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        foreach (var item in json.RootElement.GetProperty("items").EnumerateArray())
        {
            if (item.GetProperty("occurrenceId").GetGuid() == occurrenceId)
            {
                return item.GetProperty("availableSlots").GetInt32();
            }
        }

        return null;
    }

    private static async Task<int> DetailsSlotsAsync(HttpClient client, string token, Guid matchId)
    {
        var (status, raw) = await GetDetailsAsync(client, token, matchId);
        Assert.Equal(HttpStatusCode.OK, status);
        return DetailsAvailableSlots(raw);
    }
}
