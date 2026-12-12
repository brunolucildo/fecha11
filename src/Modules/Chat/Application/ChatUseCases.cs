using Fecha11.Modules.Chat.Domain;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Notifications;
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
    IOccurrenceRecipientsLookup recipientsLookup,
    INotificationPublisher notificationPublisher,
    TimeProvider timeProvider)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;
    private const string Fallback = "Participante";

    /// <summary>Quem leu o chat há menos que isso (polling) não recebe aviso: já está com a tela aberta.</summary>
    private static readonly TimeSpan NoticeQuietWindow = TimeSpan.FromSeconds(30);

    /// <summary>A leitura só regrava <c>LastSeenAt</c> quando ele está mais velho que isso (evita um UPDATE por polling).</summary>
    private static readonly TimeSpan SeenRefresh = TimeSpan.FromSeconds(20);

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

        await MarkSeenAsync(userId, occurrenceId, cancellationToken);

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

        await NotifyAsync(userId, matchId, occurrenceId, access.Summary.OrganizerId, message.CreatedAt, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var names = await ResolveNamesAsync([userId], cancellationToken);
        return new ChatResult<ChatMessageView>(ChatOutcome.Ok, ToView(message, userId, names));
    }

    /// <summary>
    /// Aviso agregado (spec 0026, D5), na mesma transação da mensagem: cada destinatário (organizador e
    /// confirmados, menos o autor) ganha no máximo um aviso até abrir o chat. O UPDATE condicional é atômico e
    /// devolve só quem passou de "sem aviso" a "avisado"; quem leu o chat há menos de 30 s não é avisado.
    /// </summary>
    private async Task NotifyAsync(
        Guid authorId,
        Guid matchId,
        Guid occurrenceId,
        Guid organizerId,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var confirmed = await recipientsLookup.GetRecipientsAsync(
            [occurrenceId], [ActiveReservationStatus.Confirmed], cancellationToken);
        var recipients = confirmed
            .Select(r => r.UserId)
            .Append(organizerId)
            .Where(id => id != authorId)
            .Distinct()
            .Order()
            .ToArray();

        // Quem deixou de ser destinatário (cancelou/foi removido) não carrega aviso pendente.
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            UPDATE "ChatReadStates" SET "NoticePending" = false, "UpdatedAt" = {now}
            WHERE "OccurrenceId" = {occurrenceId} AND "NoticePending" AND NOT ("UserId" = ANY({recipients}))
            """,
            cancellationToken);

        if (recipients.Length == 0)
        {
            return;
        }

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "ChatReadStates" ("OccurrenceId", "UserId", "NoticePending", "LastSeenAt", "UpdatedAt")
            SELECT {occurrenceId}, u, false, NULL, {now} FROM unnest({recipients}) AS u
            ON CONFLICT ("OccurrenceId", "UserId") DO NOTHING
            """,
            cancellationToken);

        var quietBefore = now - NoticeQuietWindow;
        var toNotify = await dbContext.Database.SqlQuery<Guid>(
            $"""
            UPDATE "ChatReadStates" SET "NoticePending" = true, "UpdatedAt" = {now}
            WHERE "OccurrenceId" = {occurrenceId} AND "UserId" = ANY({recipients})
              AND NOT "NoticePending" AND ("LastSeenAt" IS NULL OR "LastSeenAt" < {quietBefore})
            RETURNING "UserId" AS "Value"
            """).ToListAsync(cancellationToken);

        foreach (var recipient in toNotify)
        {
            notificationPublisher.Publish(new NotificationRequest(
                NotificationTypes.MatchChatMessages, recipient, null, matchId, occurrenceId, null));
        }
    }

    /// <summary>Abrir o chat zera o aviso pendente e marca a leitura (só regrava <c>LastSeenAt</c> quando velho).</summary>
    private async Task MarkSeenAsync(Guid userId, Guid occurrenceId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var stale = now - SeenRefresh;
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "ChatReadStates" AS s ("OccurrenceId", "UserId", "NoticePending", "LastSeenAt", "UpdatedAt")
            VALUES ({occurrenceId}, {userId}, false, {now}, {now})
            ON CONFLICT ("OccurrenceId", "UserId") DO UPDATE
              SET "NoticePending" = false, "LastSeenAt" = {now}, "UpdatedAt" = {now}
              WHERE s."NoticePending" OR s."LastSeenAt" IS NULL OR s."LastSeenAt" < {stale}
            """,
            cancellationToken);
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
