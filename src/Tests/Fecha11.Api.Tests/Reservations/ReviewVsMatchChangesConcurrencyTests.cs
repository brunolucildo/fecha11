using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;
using static Fecha11.Api.Tests.Matches.MatchCreationTests;
using static Fecha11.Api.Tests.Matches.ReservationTestSupport;
using static Fecha11.Api.Tests.Reservations.ReviewReservationConcurrencyTests;
using static Fecha11.Api.Tests.Reservations.ReviewReservationTestSupport;

namespace Fecha11.Api.Tests.Reservations;

/// <summary>
/// Concorrência entre revisão de reserva (aprovar/rejeitar) e alterações da
/// partida (cancelar partida; editar faixa etária) contra Postgres real.
/// Ambas as partes travam a ocorrência (<c>FOR NO KEY UPDATE</c>); o teste
/// segura a trava numa conexão externa, enfileira as duas requisições
/// (confirmado em <c>pg_stat_activity</c>) e então solta a trava. Qualquer
/// ordem de execução é aceita desde que o estado final seja coerente.
/// </summary>
public sealed class ReviewVsMatchChangesConcurrencyTests
{
    private const string MatchFrozenType = "https://fecha11.app/errors/match-frozen";

    [Fact]
    public async Task Reject_racing_match_cancel_serializes_into_a_coherent_final_state()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rmc-org");
        var playerEmail = UniqueEmail("rmc-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);
            var fixture = await InsertOccurrenceAsync(factory, organizerId, totalCapacity: 3, approvalMode: MatchApprovalMode.Manual);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);
            var connectionString = GetConnectionString(factory);

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            var pendingReject = PostReviewAsync(client, "reject", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken);
            var pendingCancel = PostCancelMatchAsync(client, fixture.MatchId, organizerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            await transaction.CommitAsync();

            using var rejectResponse = await pendingReject.WaitAsync(TimeSpan.FromSeconds(60));
            using var cancelResponse = await pendingCancel.WaitAsync(TimeSpan.FromSeconds(60));
            var reject = await ReadReviewOutcomeAsync(rejectResponse);

            Assert.True((int)cancelResponse.StatusCode < 500, $"Cancelamento devolveu {(int)cancelResponse.StatusCode}.");
            Assert.Equal(HttpStatusCode.OK, cancelResponse.StatusCode);
            Assert.DoesNotContain((int)reject.Status, Enumerable.Range(500, 100));

            var reservation = await ReadRowAsync(factory, reservationId);
            var (matchStatus, occurrenceStatus) = await ReadMatchAndOccurrenceStatusAsync(factory, fixture.MatchId, fixture.OccurrenceId);
            Assert.Equal(MatchStatus.Cancelled, matchStatus);
            Assert.Equal(MatchOccurrenceStatus.Cancelled, occurrenceStatus);

            if (reject.Status == HttpStatusCode.OK)
            {
                // Rejeição venceu: ocorreu antes do cancelamento.
                Assert.Equal("Rejected", reject.ReservationStatus);
                Assert.Equal(MatchReservationStatus.Rejected, reservation.Status);
            }
            else
            {
                // Cancelamento venceu: a rejeição vê a ocorrência fechada e não grava nada.
                Assert.Equal(HttpStatusCode.Conflict, reject.Status);
                Assert.Equal(OccurrenceClosedType, reject.ProblemType);
                Assert.Equal(MatchReservationStatus.Pending, reservation.Status);
            }

            var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
            Assert.Equal(1, state.ConfirmedCount);
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    [Fact]
    public async Task Approve_racing_age_range_edit_yields_either_confirmed_or_age_not_allowed_with_coherent_state()
    {
        await using var factory = new MatchTestFactory();
        using var client = factory.CreateClient();
        var organizerEmail = UniqueEmail("rap-org");
        var playerEmail = UniqueEmail("rap-player");

        try
        {
            var (organizerId, organizerToken) = await CreateVerifiedUserAsync(factory, client, organizerEmail);
            var (playerId, _) = await CreateVerifiedUserAsync(factory, client, playerEmail);

            // Jogador com 30 anos na data da partida; faixa original 18–45 (aceita).
            await SetBirthDateAsync(factory, playerId, DateOnly.FromDateTime(DateTime.UtcNow).AddYears(-30));
            var fixture = await InsertOccurrenceAsync(
                factory,
                organizerId,
                totalCapacity: 3,
                approvalMode: MatchApprovalMode.Manual,
                minAge: 18,
                maxAge: 45);
            var reservationId = await AddReviewReservationAsync(factory, fixture.OccurrenceId, playerId, MatchReservationStatus.Pending);
            var connectionString = GetConnectionString(factory);

            // PATCH com a mesma partida, mas maxAge reduzido para 25 (jogador de 30 fica de fora).
            var editBody = ValidBody();
            editBody["maxAge"] = 25;

            await using var holder = new NpgsqlConnection(connectionString);
            await holder.OpenAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await LockOccurrenceRowAsync(holder, transaction, fixture.OccurrenceId);
            var holderPid = await GetBackendPidAsync(holder, transaction);

            var pendingApprove = PostReviewAsync(client, "approve", fixture.MatchId, fixture.OccurrenceId, reservationId, organizerToken);
            var pendingEdit = PatchMatchAsync(client, fixture.MatchId, editBody, organizerToken);
            await WaitUntilBlockedOnOccurrenceLockAsync(connectionString, minimumWaiting: 2, holderPid: holderPid);

            await transaction.CommitAsync();

            using var approveResponse = await pendingApprove.WaitAsync(TimeSpan.FromSeconds(60));
            using var editResponse = await pendingEdit.WaitAsync(TimeSpan.FromSeconds(60));
            var approve = await ReadReviewOutcomeAsync(approveResponse);

            var reservation = await ReadRowAsync(factory, reservationId);
            var maxAge = await ReadMaxAgeAsync(factory, fixture.MatchId);

            if (approve.Status == HttpStatusCode.OK)
            {
                // Aprovação venceu: o jogador passa a ser confirmado; a R13 congela a
                // faixa etária, então a edição recebe 409 match-frozen e nada muda.
                Assert.Equal("Confirmed", approve.ReservationStatus);
                Assert.Equal(MatchReservationStatus.Confirmed, reservation.Status);
                Assert.Equal(HttpStatusCode.Conflict, editResponse.StatusCode);
                Assert.Equal(MatchFrozenType, (await ReadReviewOutcomeAsync(editResponse)).ProblemType);
                Assert.Equal(45, maxAge);
                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                Assert.Equal(2, state.ConfirmedCount);
            }
            else
            {
                // Edição venceu: a aprovação relê a faixa nova sob a trava e recusa a idade.
                Assert.Equal(HttpStatusCode.OK, editResponse.StatusCode);
                Assert.Equal(HttpStatusCode.UnprocessableEntity, approve.Status);
                Assert.Equal(AgeNotAllowedType, approve.ProblemType);
                Assert.Equal(MatchReservationStatus.Pending, reservation.Status);
                Assert.Equal(25, maxAge);
                var state = await AssertInvariantAsync(factory, fixture.OccurrenceId);
                Assert.Equal(1, state.ConfirmedCount);
            }
        }
        finally
        {
            await CleanupAsync(factory, organizerEmail);
            await CleanupAsync(factory, playerEmail);
        }
    }

    private static Task<HttpResponseMessage> PostCancelMatchAsync(HttpClient client, Guid matchId, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{MatchesPath}/{matchId}/cancel");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static Task<HttpResponseMessage> PatchMatchAsync(HttpClient client, Guid matchId, object body, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, $"{MatchesPath}/{matchId}")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static async Task<(MatchStatus Match, MatchOccurrenceStatus Occurrence)> ReadMatchAndOccurrenceStatusAsync(
        WebApplicationFactory<Program> factory,
        Guid matchId,
        Guid occurrenceId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var matchStatus = await db.Set<Match>().AsNoTracking().Where(m => m.Id == matchId).Select(m => m.Status).SingleAsync();
        var occurrenceStatus = await db.Set<MatchOccurrence>().AsNoTracking().Where(o => o.Id == occurrenceId).Select(o => o.Status).SingleAsync();
        return (matchStatus, occurrenceStatus);
    }

    private static async Task<int?> ReadMaxAgeAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<Match>().AsNoTracking().Where(m => m.Id == matchId).Select(m => m.MaxAge).SingleAsync();
    }
}
