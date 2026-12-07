using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;

namespace Fecha11.Api.Tests.Matches;

/// <summary>
/// Fatia 1c da spec 0010 (plano <c>.plans/0010-reservation-request-auto-approval-capacity-plan.md</c>,
/// R9, R10, R11, R13), contra Postgres real.
///
/// Cobre: vagas reais (<c>TotalCapacity - ConfirmedCount</c>) na listagem, no
/// filtro "com vaga" e na ordenação por disponibilidade; <c>address</c> condicional
/// nos detalhes; <c>myReservationStatus</c> e <c>confirmedCount</c>; e a edição
/// (<c>PATCH</c>) com capacidade abaixo/igual/acima de <c>ConfirmedCount</c>,
/// congelamento com confirmado além do organizador, reenvio idempotente e
/// concorrência PATCH x reserva.
///
/// Fixtures de partida com reservas Confirmed vêm do <c>POST</c> real
/// (<c>Automatic</c>); reservas Pending são gravadas direto no banco, porque
/// Pending não altera <c>ConfirmedCount</c>.
/// </summary>
public sealed class MatchReservedSlotsTests
{
    private const string CapacityBelowConfirmedType = "https://fecha11.app/errors/capacity-below-confirmed";
    private const string MatchFrozenType = "https://fecha11.app/errors/match-frozen";
    private const string FixtureName = "Fixture solicitação 0010";
    private const string FixtureStreet = "Rua Augusta, 123";
    private const string FixtureZip = "01305000";

    // ---------------------------------------------------------------------
    // Listagem: vagas reais (R9, R11).
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Pending_does_not_consume_slot_while_confirmed_does()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("slots-mix-org");
        var confirmedEmail = UniqueEmail("slots-mix-conf");
        var pendingEmail = UniqueEmail("slots-mix-pend");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, confirmedToken) = await CreateVerifiedUserAsync(factory, client, confirmedEmail);
            var (pendingId, _) = await CreateVerifiedUserAsync(factory, client, pendingEmail);
            var day = Day(1);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: StartOn(day));

            // Confirmada via fluxo real (Automatic): consome vaga.
            var confirmed = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, confirmedToken));
            Assert.Equal("Confirmed", confirmed.ReservationStatus);
            // Pendente gravada direto: não pode consumir vaga.
            await AddReservationAsync(factory, fixture.OccurrenceId, pendingId, MatchReservationStatus.Pending);

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount); // organizador + confirmada; a pendente fica fora

            var list = await ListAsync(client, confirmedToken, $"startsOnDate={Iso(day)}");
            Assert.Equal(3, SlotsOf(list, fixture.OccurrenceId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, confirmedEmail);
            await CleanupAsync(factory, pendingEmail);
        }
    }

    [Fact]
    public async Task Capacity_one_match_is_born_with_zero_slots_because_organizer_takes_the_seat()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("slots-cap1");

        try
        {
            var (organizerId, token) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var body = ValidBody();
            body["totalCapacity"] = 1;
            body["minimumPlayers"] = 1;

            using var created = await PostMatchAsync(client, body, token);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var matchId = createdJson.RootElement.GetProperty("id").GetGuid();
            var occurrenceId = await OccurrenceIdOfMatchAsync(factory, matchId);

            var state = await AssertInvariantAsync(factory, occurrenceId);
            Assert.Equal(1, state.ConfirmedCount);

            var list = await ListAsync(client, token, $"startsOnDate={Iso(DateOnly.FromDateTime(FutureStart().UtcDateTime))}");
            Assert.Equal(0, SlotsOf(list, occurrenceId));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
        }
    }

    [Fact]
    public async Task Has_available_slots_filter_hides_full_match()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("slots-filter-org");
        var viewerEmail = UniqueEmail("slots-filter-view");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, viewerToken) = await CreateVerifiedUserAsync(factory, client, viewerEmail);
            var day = Day(3);
            var full = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 1, startsAt: StartOn(day));
            var open = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, startsAt: StartOn(day));

            var all = await ListAsync(client, viewerToken, $"startsOnDate={Iso(day)}");
            Assert.Equal(0, SlotsOf(all, full.OccurrenceId));
            Assert.Equal(1, SlotsOf(all, open.OccurrenceId));

            var withSlots = await ListAsync(client, viewerToken, $"startsOnDate={Iso(day)}&hasAvailableSlots=true");
            Assert.Equal(new[] { open.OccurrenceId }, IdsOf(withSlots));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, viewerEmail);
        }
    }

    [Fact]
    public async Task Availability_sort_uses_real_slots_not_capacity()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("slots-sort-org");
        var viewerEmail = UniqueEmail("slots-sort-view");

        try
        {
            var (organizerId, viewerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            await CreateVerifiedUserAsync(factory, client, viewerEmail);
            var day = Day(4);

            // A: capacidade 6, 1 confirmada -> 5 vagas.
            var roomy = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 6, startsAt: StartOn(day));
            // B: capacidade 8 (maior), 6 confirmadas -> 2 vagas. Ordenar por capacidade daria B antes de A.
            var crowded = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 8, startsAt: StartOn(day));
            await SetConfirmedCountAsync(factory, crowded.OccurrenceId, 6);

            var list = await ListAsync(client, viewerToken, $"startsOnDate={Iso(day)}&sortBy=Availability");
            Assert.Equal(5, SlotsOf(list, roomy.OccurrenceId));
            Assert.Equal(2, SlotsOf(list, crowded.OccurrenceId));
            Assert.Equal(new[] { roomy.OccurrenceId, crowded.OccurrenceId }, IdsOf(list));
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, viewerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Detalhes: address condicional (R10), myReservationStatus, confirmedCount.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Confirmed_player_sees_address_confirmed_count_and_status()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("det-conf-org");
        var playerEmail = UniqueEmail("det-conf-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);

            var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            Assert.Equal("Confirmed", outcome.ReservationStatus);

            var (status, raw) = await GetDetailsAsync(client, playerToken, fixture.MatchId);
            Assert.Equal(HttpStatusCode.OK, status);
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;

            Assert.Equal("Confirmed", root.GetProperty("myReservationStatus").GetString());
            Assert.Equal(2, root.GetProperty("confirmedCount").GetInt32());
            Assert.Equal(3, root.GetProperty("availableSlots").GetInt32());

            var address = root.GetProperty("address");
            Assert.Equal(FixtureStreet, address.GetProperty("street").GetString());
            Assert.Equal(FixtureZip, address.GetProperty("zipCode").GetString());
            AssertNoCoordinates(raw);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Pending_player_gets_null_address_and_no_street_or_zip_in_raw_json()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("det-pend-org");
        var playerEmail = UniqueEmail("det-pend-player");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);
            await AddReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);

            var (status, raw) = await GetDetailsAsync(client, playerToken, fixture.MatchId);
            Assert.Equal(HttpStatusCode.OK, status);
            using var json = JsonDocument.Parse(raw);
            var root = json.RootElement;

            Assert.Equal("Pending", root.GetProperty("myReservationStatus").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("address").ValueKind);
            Assert.Equal(1, root.GetProperty("confirmedCount").GetInt32()); // pendente não conta
            Assert.Equal(4, root.GetProperty("availableSlots").GetInt32());
            AssertNoStreetOrZip(raw);
            AssertNoCoordinates(raw);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task User_without_active_reservation_gets_null_address_and_no_street_or_zip_in_raw_json()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("det-none-org");
        var strangerEmail = UniqueEmail("det-none-stranger");
        var cancelledEmail = UniqueEmail("det-none-cancelled");

        try
        {
            var (organizerId, _) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, strangerToken) = await CreateVerifiedUserAsync(factory, client, strangerEmail);
            var (cancelledId, cancelledToken) = await CreateVerifiedUserAsync(factory, client, cancelledEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic);
            await AddReservationAsync(factory, fixture.OccurrenceId, cancelledId, MatchReservationStatus.Cancelled);

            foreach (var token in new[] { strangerToken, cancelledToken })
            {
                var (status, raw) = await GetDetailsAsync(client, token, fixture.MatchId);
                Assert.Equal(HttpStatusCode.OK, status);
                using var json = JsonDocument.Parse(raw);
                var root = json.RootElement;

                Assert.Equal(JsonValueKind.Null, root.GetProperty("myReservationStatus").ValueKind);
                Assert.Equal(JsonValueKind.Null, root.GetProperty("address").ValueKind);
                AssertNoStreetOrZip(raw);
                AssertNoCoordinates(raw);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, strangerEmail);
            await CleanupAsync(factory, cancelledEmail);
        }
    }

    // ---------------------------------------------------------------------
    // PATCH: capacidade e congelamento (R13, 0006 R8).
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Capacity_below_confirmed_returns_409_and_persists_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("patch-below-org");
        var playerEmail = UniqueEmail("patch-below-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var start = FutureStart();
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: start);
            await PostConfirmedAsync(client, fixture, playerToken);

            using var response = await PatchAsync(client, fixture.MatchId, StoredBody(start, capacity: 1), organizerToken);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(CapacityBelowConfirmedType, await ProblemTypeAsync(response));
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(5, state.TotalCapacity);
            Assert.Equal(2, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Capacity_equal_to_confirmed_is_accepted()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("patch-equal-org");
        var playerEmail = UniqueEmail("patch-equal-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var start = FutureStart();
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: start);
            await PostConfirmedAsync(client, fixture, playerToken);

            using var response = await PatchAsync(client, fixture.MatchId, StoredBody(start, capacity: 2), organizerToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.TotalCapacity);
            Assert.Equal(2, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Capacity_above_confirmed_is_accepted_and_confirmed_count_is_unchanged()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("patch-above-org");
        var playerEmail = UniqueEmail("patch-above-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var start = FutureStart();
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: start);
            await PostConfirmedAsync(client, fixture, playerToken);

            using var response = await PatchAsync(client, fixture.MatchId, StoredBody(start, capacity: 7), organizerToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(7, state.TotalCapacity);
            Assert.Equal(2, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Capacity_below_confirmed_is_checked_before_frozen_fields()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("patch-order-org");
        var playerEmail = UniqueEmail("patch-order-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var start = FutureStart();
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: start);
            await PostConfirmedAsync(client, fixture, playerToken);

            // Capacidade abaixo das confirmadas E nome alterado (congelado): vence capacity-below-confirmed.
            var body = StoredBody(start, capacity: 1);
            body["name"] = "Outro nome";
            using var response = await PatchAsync(client, fixture.MatchId, body, organizerToken);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(CapacityBelowConfirmedType, await ProblemTypeAsync(response));
            Assert.Equal(FixtureName, (await ReadMatchAsync(factory, fixture.MatchId)).Name);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Frozen_field_change_with_other_confirmed_returns_409_match_frozen_and_persists_nothing()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("patch-frozen-org");
        var playerEmail = UniqueEmail("patch-frozen-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var start = FutureStart();
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: start);
            await PostConfirmedAsync(client, fixture, playerToken);

            var mutations = new (string Label, Action<Dictionary<string, object?>> Mutate)[]
            {
                ("nome", b => b["name"] = "Outro nome"),
                ("inicio", b => { var s = start.AddHours(1); b["startsAt"] = s; b["endsAt"] = s.AddHours(2); }),
                ("duracao", b => b["endsAt"] = start.AddHours(3)),
                ("jogadores minimos", b => b["minimumPlayers"] = 2),
                ("preco", b => { b["isFree"] = false; b["pricePerParticipant"] = 10m; }),
                ("faixa etaria", b => b["minAge"] = 18),
                ("modo de aprovacao", b => b["approvalMode"] = "Manual"),
                ("categoria", b => b["sportCategoryId"] = "Society"),
                ("endereco (bairro)", b => b["addressNeighborhood"] = "Bela Vista"),
            };

            var failures = new List<string>();
            foreach (var (label, mutate) in mutations)
            {
                var body = StoredBody(start, capacity: 5);
                mutate(body);
                using var response = await PatchAsync(client, fixture.MatchId, body, organizerToken);
                var type = await ProblemTypeAsync(response);
                if (response.StatusCode != HttpStatusCode.Conflict || type != MatchFrozenType)
                {
                    failures.Add($"{label}: {(int)response.StatusCode} {type}");
                }
            }

            Assert.True(failures.Count == 0, "Mudanças congeladas não bloquearam: " + string.Join("; ", failures));
            Assert.Equal(FixtureName, (await ReadMatchAsync(factory, fixture.MatchId)).Name);
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(5, state.TotalCapacity);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Description_instructions_and_capacity_stay_editable_with_other_confirmed()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("patch-free-org");
        var playerEmail = UniqueEmail("patch-free-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var start = FutureStart();
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: start);
            await PostConfirmedAsync(client, fixture, playerToken);

            var body = StoredBody(start, capacity: 6);
            body["description"] = "Descrição nova";
            body["additionalInstructions"] = "Trazer coletes";
            using var response = await PatchAsync(client, fixture.MatchId, body, organizerToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var match = await ReadMatchAsync(factory, fixture.MatchId);
            Assert.Equal("Descrição nova", match.Description);
            Assert.Equal("Trazer coletes", match.AdditionalInstructions);
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(6, state.TotalCapacity);
            Assert.Equal(2, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Pending_only_does_not_freeze_edit_as_in_0006()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("patch-pend-org");
        var pendingEmail = UniqueEmail("patch-pend-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (pendingId, _) = await CreateVerifiedUserAsync(factory, client, pendingEmail);
            var start = FutureStart();
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: start);
            await AddReservationAsync(factory, fixture.OccurrenceId, pendingId, MatchReservationStatus.Pending);

            var body = StoredBody(start.AddHours(1), capacity: 5);
            body["name"] = "Nome livre";
            body["startsAt"] = start.AddHours(1);
            body["endsAt"] = start.AddHours(3);
            using var response = await PatchAsync(client, fixture.MatchId, body, organizerToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Nome livre", (await ReadMatchAsync(factory, fixture.MatchId)).Name);
            await AssertInvariantAsync(factory, fixture.OccurrenceId);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, pendingEmail);
        }
    }

    [Fact]
    public async Task Resending_equivalent_body_with_other_confirmed_is_not_conflict()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("patch-resend-org");
        var playerEmail = UniqueEmail("patch-resend-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var start = FutureStart();
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 5, approvalMode: MatchApprovalMode.Automatic, startsAt: start);
            await PostConfirmedAsync(client, fixture, playerToken);

            // Só variações dentro do conjunto que o congelamento normaliza (plano 0010, linha 42):
            // trim do nome, UF maiúscula, horários em UTC, preço nulo se gratuita, enum sem caixa.
            // Fora dele ficam rua/CEP com espaços (comparados ordinalmente, como na 0006, onde
            // mudar o endereço dispara nova geocodificação) e categoria em minúscula (400 pré-existente).
            var variants = new (string Label, Action<Dictionary<string, object?>> Mutate)[]
            {
                ("identico", _ => { }),
                ("nome com espacos", b => b["name"] = "  " + FixtureName + "  "),
                ("UF minuscula", b => b["addressState"] = "sp"),
                ("modo minusculo", b => b["approvalMode"] = "automatic"),
                ("horario em outro offset", b =>
                {
                    b["startsAt"] = start.ToOffset(TimeSpan.FromHours(-3));
                    b["endsAt"] = start.AddHours(2).ToOffset(TimeSpan.FromHours(-3));
                }),
                ("preco em partida gratuita", b => b["pricePerParticipant"] = 99m),
            };

            var failures = new List<string>();
            foreach (var (label, mutate) in variants)
            {
                var body = StoredBody(start, capacity: 5);
                mutate(body);
                using var response = await PatchAsync(client, fixture.MatchId, body, organizerToken);
                if (response.StatusCode != HttpStatusCode.OK)
                {
                    failures.Add($"{label}: {(int)response.StatusCode} {await ProblemTypeAsync(response)}");
                }
            }

            Assert.True(failures.Count == 0, "Reenvio equivalente não deveria dar erro: " + string.Join("; ", failures));
            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(2, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Concorrência: PATCH de capacidade x reserva automática.
    // ---------------------------------------------------------------------

    [Fact]
    public async Task Concurrent_capacity_patch_and_reservation_keep_confirmed_within_capacity()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("patch-conc-org");
        var playerEmail = UniqueEmail("patch-conc-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (_, playerToken) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var start = FutureStart();
            // Capacidade 2 com só o organizador confirmado: a reserva e o PATCH (capacidade 1) disputam a mesma vaga.
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 2, approvalMode: MatchApprovalMode.Automatic, startsAt: start);

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var reserveTask = Task.Run(async () =>
            {
                await gate.Task;
                return await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
            });
            var patchTask = Task.Run(async () =>
            {
                await gate.Task;
                using var response = await PatchAsync(client, fixture.MatchId, StoredBody(start, capacity: 1), organizerToken);
                return (response.StatusCode, await ProblemTypeAsync(response));
            });

            gate.SetResult();
            var reserve = await reserveTask.WaitAsync(TimeSpan.FromSeconds(120));
            var (patchStatus, patchType) = await patchTask.WaitAsync(TimeSpan.FromSeconds(120));

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);

            // Exatamente um dos dois vence, na ordem que a trava impuser:
            // (a) reserva primeiro: confirma (2/2), PATCH cai com capacity-below-confirmed;
            // (b) PATCH primeiro: capacidade 1, reserva cai com occurrence-full.
            if (reserve.Status == HttpStatusCode.Created)
            {
                Assert.Equal("Confirmed", reserve.ReservationStatus);
                Assert.Equal(HttpStatusCode.Conflict, patchStatus);
                Assert.Equal(CapacityBelowConfirmedType, patchType);
                Assert.Equal(2, state.TotalCapacity);
                Assert.Equal(2, state.ConfirmedCount);
            }
            else
            {
                Assert.Equal(HttpStatusCode.Conflict, reserve.Status);
                Assert.Equal(OccurrenceFullType, reserve.ProblemType);
                Assert.Equal(HttpStatusCode.OK, patchStatus);
                Assert.Equal(1, state.TotalCapacity);
                Assert.Equal(1, state.ConfirmedCount);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    // ---------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------

    /// <summary>Dia de teste isolado (futuro distante; listagem filtra por <c>startsOnDate</c>).</summary>
    private static DateOnly Day(int offset) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(500 + offset);

    /// <summary>20:00 UTC do dia (mesmo horário das fixtures de 0010).</summary>
    private static DateTimeOffset StartOn(DateOnly day) => new(day.ToDateTime(new TimeOnly(20, 0)), TimeSpan.Zero);

    private static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<JsonElement> ListAsync(HttpClient client, string token, string query)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{MatchesPath}?{query}&pageSize=100");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    private static int? SlotsOf(JsonElement list, Guid occurrenceId)
    {
        foreach (var item in list.GetProperty("items").EnumerateArray())
        {
            if (item.GetProperty("occurrenceId").GetGuid() == occurrenceId)
            {
                return item.GetProperty("availableSlots").GetInt32();
            }
        }

        return null;
    }

    private static IReadOnlyList<Guid> IdsOf(JsonElement list) =>
        list.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("occurrenceId").GetGuid()).ToList();

    private static async Task<(HttpStatusCode Status, string Raw)> GetDetailsAsync(HttpClient client, string token, Guid matchId)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"{MatchesPath}/{matchId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static Task<HttpResponseMessage> PatchAsync(HttpClient client, Guid matchId, object body, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, $"{MatchesPath}/{matchId}") { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static async Task<string?> ProblemTypeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        using var json = JsonDocument.Parse(body);
        return json.RootElement.TryGetProperty("type", out var type) ? type.GetString() : null;
    }

    /// <summary>Corpo completo do PATCH com os valores gravados pela fixture (todo campo editável, R-PATCH).</summary>
    private static Dictionary<string, object?> StoredBody(DateTimeOffset start, int capacity) => new()
    {
        ["name"] = FixtureName,
        ["description"] = null,
        ["sportCategoryId"] = "Futsal",
        ["competitionLevelId"] = "Recreativo",
        ["minAge"] = null,
        ["maxAge"] = null,
        ["isFree"] = true,
        ["pricePerParticipant"] = null,
        ["approvalMode"] = "Automatic",
        ["additionalInstructions"] = null,
        ["startsAt"] = start,
        ["endsAt"] = start.AddHours(2),
        ["totalCapacity"] = capacity,
        ["minimumPlayers"] = 1,
        ["addressStreet"] = FixtureStreet,
        ["addressNeighborhood"] = "Consolação",
        ["addressCity"] = "São Paulo",
        ["addressState"] = "SP",
        ["addressZipCode"] = FixtureZip,
    };

    private static async Task PostConfirmedAsync(HttpClient client, Fixture fixture, string playerToken)
    {
        var outcome = await ReadOutcomeAsync(await PostReservationAsync(client, fixture.MatchId, fixture.OccurrenceId, playerToken));
        Assert.Equal(HttpStatusCode.Created, outcome.Status);
        Assert.Equal("Confirmed", outcome.ReservationStatus);
    }

    private static async Task<Guid> OccurrenceIdOfMatchAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>().AsNoTracking().Where(o => o.MatchId == matchId).Select(o => o.Id).SingleAsync();
    }

    private static async Task<Match> ReadMatchAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Match>().AsNoTracking().SingleAsync(m => m.Id == matchId);
    }

    /// <summary>Fixture direto no banco: só para simular volume de confirmadas que a listagem lê (sem linhas de reserva).</summary>
    private static async Task SetConfirmedCountAsync(WebApplicationFactory<Program> factory, Guid occurrenceId, int confirmedCount)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<MatchOccurrence>()
            .Where(o => o.Id == occurrenceId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(o => o.ConfirmedCount, confirmedCount));
    }

    private static void AssertNoStreetOrZip(string raw)
    {
        Assert.DoesNotContain(FixtureStreet, raw);
        Assert.DoesNotContain("Rua Augusta", raw);
        Assert.DoesNotContain(FixtureZip, raw);
    }

    private static void AssertNoCoordinates(string raw)
    {
        var lowered = raw.ToLowerInvariant();
        Assert.DoesNotContain("latitude", lowered);
        Assert.DoesNotContain("longitude", lowered);
        Assert.DoesNotContain("coordinates", lowered);
    }
}
