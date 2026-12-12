using Fecha11.Modules.Reviews.Domain;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reviews.Application;

/// <summary>Avaliação do próprio usuário, como volta da API.</summary>
public sealed record MyReview(short Rating, string? Comment, DateTimeOffset CreatedAt, DateTimeOffset CanEditUntil, bool CanEdit);

public enum SubmitReviewOutcome
{
    Created,
    Updated,
    Invalid,
    NotFound,
    Refused,
}

public sealed record SubmitReviewResult(SubmitReviewOutcome Outcome, string? Refusal = null, MyReview? Review = null);

public sealed record MyReviewState(bool CanReview, string? Reason, MyReview? Review);

/// <summary>
/// Enviar e consultar a própria avaliação (spec 0021). Ordem fixa de erros: validação (400) → ocorrência
/// inexistente ou de outra partida (404) → organizador (403) → sem reserva Confirmed (403) →
/// cancelada (409) → não terminou (409) → janela de edição fechada (409). O comentário nunca é
/// logado nem devolvido em erro.
/// </summary>
public sealed class ReviewUseCases(
    DbContext dbContext,
    IOccurrenceSummaryLookup occurrenceSummaryLookup,
    IReservationStatusLookup reservationStatusLookup,
    TimeProvider timeProvider)
{
    public async Task<SubmitReviewResult> SubmitAsync(
        Guid userId,
        Guid matchId,
        Guid occurrenceId,
        int rating,
        string? comment,
        CancellationToken cancellationToken)
    {
        var clean = ReviewRules.SanitizeComment(comment);
        if (!ReviewRules.IsValidRating(rating) || (clean is not null && clean.Length > ReviewRules.MaxCommentLength))
        {
            return new SubmitReviewResult(SubmitReviewOutcome.Invalid);
        }

        var occurrence = await FindOccurrenceAsync(matchId, occurrenceId, cancellationToken);
        if (occurrence is null)
        {
            return new SubmitReviewResult(SubmitReviewOutcome.NotFound);
        }

        var now = timeProvider.GetUtcNow();
        var reservation = await reservationStatusLookup.GetMyReservationAsync(userId, occurrenceId, cancellationToken);
        if (ReviewRules.Evaluate(occurrence, userId, reservation.ActiveStatus, now) is { } refusal)
        {
            return new SubmitReviewResult(SubmitReviewOutcome.Refused, refusal);
        }

        var windowStart = now - ReviewRules.EditWindow;
        var rows = await dbContext.Database.SqlQuery<UpsertRow>(
                $"""
                INSERT INTO "Reviews" ("Id", "OccurrenceId", "AuthorId", "OrganizerId", "Rating", "Comment", "CreatedAt", "UpdatedAt")
                VALUES ({Guid.NewGuid()}, {occurrenceId}, {userId}, {occurrence.OrganizerId}, {(short)rating}, CAST({clean} AS varchar(500)), {now}, {now})
                ON CONFLICT ("OccurrenceId", "AuthorId") DO UPDATE
                    SET "Rating" = EXCLUDED."Rating", "Comment" = EXCLUDED."Comment", "UpdatedAt" = EXCLUDED."UpdatedAt"
                    WHERE "Reviews"."CreatedAt" > {windowStart}
                RETURNING (xmax = 0) AS "Inserted", "CreatedAt"
                """)
            .ToListAsync(cancellationToken);

        if (rows.Count == 0)
        {
            return new SubmitReviewResult(SubmitReviewOutcome.Refused, ReviewRefusals.EditWindowClosed);
        }

        var row = rows[0];
        var review = new MyReview((short)rating, clean, row.CreatedAt, row.CreatedAt + ReviewRules.EditWindow, CanEdit: true);

        return new SubmitReviewResult(row.Inserted ? SubmitReviewOutcome.Created : SubmitReviewOutcome.Updated, Review: review);
    }

    /// <summary><c>null</c> quando a ocorrência não existe (ou é de outra partida).</summary>
    public async Task<MyReviewState?> GetMineAsync(Guid userId, Guid matchId, Guid occurrenceId, CancellationToken cancellationToken)
    {
        var occurrence = await FindOccurrenceAsync(matchId, occurrenceId, cancellationToken);
        if (occurrence is null)
        {
            return null;
        }

        var now = timeProvider.GetUtcNow();
        var reservation = await reservationStatusLookup.GetMyReservationAsync(userId, occurrenceId, cancellationToken);
        var refusal = ReviewRules.Evaluate(occurrence, userId, reservation.ActiveStatus, now);

        var existing = await dbContext.Set<Review>()
            .AsNoTracking()
            .Where(review => review.OccurrenceId == occurrenceId && review.AuthorId == userId)
            .FirstOrDefaultAsync(cancellationToken);

        MyReview? mine = null;
        if (existing is not null)
        {
            var until = existing.CreatedAt + ReviewRules.EditWindow;
            var windowOpen = now < until;
            mine = new MyReview(existing.Rating, existing.Comment, existing.CreatedAt, until, refusal is null && windowOpen);
            if (refusal is null && !windowOpen)
            {
                refusal = ReviewRefusals.EditWindowClosed;
            }
        }

        return new MyReviewState(refusal is null, refusal, mine);
    }

    private async Task<OccurrenceSummary?> FindOccurrenceAsync(Guid matchId, Guid occurrenceId, CancellationToken cancellationToken)
    {
        var summaries = await occurrenceSummaryLookup.GetAsync([occurrenceId], cancellationToken);

        return summaries.TryGetValue(occurrenceId, out var summary) && summary.MatchId == matchId ? summary : null;
    }

    private sealed class UpsertRow
    {
        public bool Inserted { get; set; }

        public DateTimeOffset CreatedAt { get; set; }
    }
}
