using Fecha11.Modules.Chat.Domain;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Reservations;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Chat.Application;

public enum ChatOutcome
{
    Ok,

    /// <summary>Ocorrência inexistente, partida divergente ou sem acesso: mesma resposta para não vazar existência.</summary>
    NotFound,

    /// <summary>Ocorrência/partida cancelada ou já encerrada: o chat vira só leitura.</summary>
    Closed,

    InvalidMessage,

    InvalidCursor,
}

public sealed record ChatResult<T>(ChatOutcome Outcome, T? Value = default)
{
    public static ChatResult<T> Of(ChatOutcome outcome) => new(outcome);
}

public sealed record ChatMessageView(long Id, string AuthorName, bool IsMine, string? Text, DateTimeOffset CreatedAt);

public sealed record ChatPage(IReadOnlyList<ChatMessageView> Items, bool CanWrite, bool HasMore);

/// <summary>
/// Chat da ocorrência (spec 0026, ADR 0030). Acesso: organizador ou participante <c>Confirmed</c>; qualquer outro
/// caso (inclusive <c>Pending</c>/<c>Waitlisted</c>, ocorrência inexistente ou de outra partida) é o mesmo
/// <see cref="ChatOutcome.NotFound"/>. Escrita: ocorrência e partida ativas e <c>now &lt; EndsAt</c>.
/// O envio trava a ocorrência (mesma trava das reservas), o que serializa envios e torna a ordem do
/// <c>Id</c> a ordem de confirmação.
/// </summary>
public sealed class ChatUseCases(
    DbContext dbContext,
    IOccurrenceSummaryLookup summaries,
    IOccurrenceSeatGate seatGate,
    IReservationStatusLookup reservations,
    IUserDisplayNameLookup displayNames,
    TimeProvider timeProvider)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;
    private const string Fallback = "Participante";

    public async Task<ChatResult<ChatPage>> ListAsync(
        Guid userId,
        Guid matchId,
        Guid occurrenceId,
        long? after,
        long? before,
        int? limit,
        CancellationToken cancellationToken)
    {
        var access = await CheckAccessAsync(userId, matchId, occurrenceId, cancellationToken);
        if (access.Summary is null)
        {
            return ChatResult<ChatPage>.Of(ChatOutcome.NotFound);
        }

        if (after is not null && before is not null)
        {
            return ChatResult<ChatPage>.Of(ChatOutcome.InvalidCursor);
        }

        var take = Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);
        var query = dbContext.Set<ChatMessage>().AsNoTracking().Where(m => m.OccurrenceId == occurrenceId);

        List<ChatMessage> rows;
        bool hasMore;
        if (after is { } afterId)
        {
            rows = await query.Where(m => m.Id > afterId).OrderBy(m => m.Id).Take(take + 1).ToListAsync(cancellationToken);
            hasMore = rows.Count > take;
            rows = rows.Take(take).ToList();
        }
        else
        {
            if (before is { } beforeId)
            {
                query = query.Where(m => m.Id < beforeId);
            }

            rows = await query.OrderByDescending(m => m.Id).Take(take + 1).ToListAsync(cancellationToken);
            hasMore = rows.Count > take;
            rows = rows.Take(take).OrderBy(m => m.Id).ToList();
        }

        var names = await ResolveNamesAsync(rows.Select(m => m.AuthorId).Distinct().ToList(), cancellationToken);
        var items = rows.Select(m => ToView(m, userId, names)).ToList();

        return new ChatResult<ChatPage>(ChatOutcome.Ok, new ChatPage(items, CanWrite(access.Summary), hasMore));
    }

    public async Task<ChatResult<ChatMessageView>> SendAsync(
        Guid userId,
        Guid matchId,
        Guid occurrenceId,
        string? text,
        CancellationToken cancellationToken)
    {
        var pre = await CheckAccessAsync(userId, matchId, occurrenceId, cancellationToken);
        if (pre.Summary is null)
        {
            return ChatResult<ChatMessageView>.Of(ChatOutcome.NotFound);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        if (await seatGate.LockOccurrenceAsync(matchId, occurrenceId, cancellationToken) is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ChatResult<ChatMessageView>.Of(ChatOutcome.NotFound);
        }

        // Reconfere sob a trava: o estado da ocorrência e a reserva não mudam mais até o commit.
        var access = await CheckAccessAsync(userId, matchId, occurrenceId, cancellationToken);
        if (access.Summary is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ChatResult<ChatMessageView>.Of(ChatOutcome.NotFound);
        }

        if (!CanWrite(access.Summary))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ChatResult<ChatMessageView>.Of(ChatOutcome.Closed);
        }

        var clean = ChatText.Clean(text);
        if (clean is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ChatResult<ChatMessageView>.Of(ChatOutcome.InvalidMessage);
        }

        var message = new ChatMessage
        {
            OccurrenceId = occurrenceId,
            AuthorId = userId,
            Text = clean,
            CreatedAt = timeProvider.GetUtcNow(),
        };
        dbContext.Set<ChatMessage>().Add(message);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var names = await ResolveNamesAsync([userId], cancellationToken);
        return new ChatResult<ChatMessageView>(ChatOutcome.Ok, ToView(message, userId, names));
    }

    private bool CanWrite(OccurrenceSummary summary) =>
        summary.MatchStatus == "Active"
        && summary.OccurrenceStatus == "Active"
        && timeProvider.GetUtcNow() < summary.EndsAt;

    private async Task<(OccurrenceSummary? Summary, bool IsOrganizer)> CheckAccessAsync(
        Guid userId,
        Guid matchId,
        Guid occurrenceId,
        CancellationToken cancellationToken)
    {
        var found = await summaries.GetAsync([occurrenceId], cancellationToken);
        if (!found.TryGetValue(occurrenceId, out var summary) || summary.MatchId != matchId)
        {
            return (null, false);
        }

        if (summary.OrganizerId == userId)
        {
            return (summary, true);
        }

        var mine = await reservations.GetMyReservationAsync(userId, occurrenceId, cancellationToken);
        return mine.ActiveStatus == ActiveReservationStatus.Confirmed ? (summary, false) : (null, false);
    }

    private async Task<Dictionary<Guid, string>> ResolveNamesAsync(IReadOnlyList<Guid> authorIds, CancellationToken cancellationToken)
    {
        var names = new Dictionary<Guid, string>();
        foreach (var id in authorIds)
        {
            names[id] = await displayNames.GetDisplayNameAsync(id, cancellationToken) ?? Fallback;
        }

        return names;
    }

    private static ChatMessageView ToView(ChatMessage message, Guid userId, Dictionary<Guid, string> names) =>
        new(
            message.Id,
            names.GetValueOrDefault(message.AuthorId, Fallback),
            message.AuthorId == userId,
            message.Text,
            message.CreatedAt);
}
