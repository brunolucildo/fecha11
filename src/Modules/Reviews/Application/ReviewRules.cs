using System.Globalization;
using System.Text;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Reservations;

namespace Fecha11.Modules.Reviews.Application;

/// <summary>Códigos de recusa de avaliação (spec 0021); viram o final do <c>type</c> do problem details.</summary>
public static class ReviewRefusals
{
    public const string OwnMatch = "review-own-match";
    public const string NotParticipant = "review-not-participant";
    public const string OccurrenceCancelled = "review-occurrence-cancelled";
    public const string OccurrenceNotEnded = "review-occurrence-not-ended";
    public const string EditWindowClosed = "review-edit-window-closed";
}

/// <summary>
/// Regras puras de elegibilidade e higienização (spec 0021), na ordem fixa de erros:
/// organizador da própria partida → sem reserva <c>Confirmed</c> → cancelada → ainda não terminou.
/// A janela de edição (7 dias do primeiro envio) é aplicada no upsert.
/// </summary>
public static class ReviewRules
{
    public const int MaxCommentLength = 500;
    public static readonly TimeSpan EditWindow = TimeSpan.FromDays(7);

    // Os status de OccurrenceSummary são texto; os valores vêm dos enums de Matches, comparados num só ponto.
    private const string CancelledStatus = "Cancelled";

    /// <summary>Primeiro motivo de recusa, ou <c>null</c> quando a ocorrência pode ser avaliada.</summary>
    public static string? Evaluate(
        OccurrenceSummary occurrence,
        Guid userId,
        ActiveReservationStatus? reservationStatus,
        DateTimeOffset now)
    {
        if (occurrence.OrganizerId == userId)
        {
            return ReviewRefusals.OwnMatch;
        }

        if (reservationStatus != ActiveReservationStatus.Confirmed)
        {
            return ReviewRefusals.NotParticipant;
        }

        if (occurrence.MatchStatus == CancelledStatus || occurrence.OccurrenceStatus == CancelledStatus)
        {
            return ReviewRefusals.OccurrenceCancelled;
        }

        return occurrence.EndsAt > now ? ReviewRefusals.OccurrenceNotEnded : null;
    }

    public static bool IsValidRating(int rating) => rating is >= 1 and <= 5;

    /// <summary>
    /// Caracteres de controle viram espaço; caracteres de formato invisíveis (bidi, zero-width) são
    /// removidos; espaços repetidos viram um só; vazio vira <c>null</c>. O tamanho é validado depois.
    /// </summary>
    public static string? SanitizeComment(string? comment)
    {
        if (comment is null)
        {
            return null;
        }

        var builder = new StringBuilder(comment.Length);
        foreach (var character in comment)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.Format)
            {
                continue;
            }

            builder.Append(char.IsControl(character) ? ' ' : character);
        }

        var clean = string.Join(' ', builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));

        return clean.Length == 0 ? null : clean;
    }
}
