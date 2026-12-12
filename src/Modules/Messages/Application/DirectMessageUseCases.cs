using Fecha11.Modules.Messages.Domain;
using Fecha11.Shared.Contracts.Groups;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Reservations;
using Fecha11.Shared.Contracts.Users;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Messages.Application;

public enum DmOutcome
{
    Ok,
    InvalidTarget,
    CannotMessageSelf,

    /// <summary>Contexto inválido, inexistente ou sem acesso: mesma resposta para todos.</summary>
    TargetNotFound,

    /// <summary>Conversa inexistente ou alheia: mesma resposta.</summary>
    ConversationNotFound,

    InvalidMessage,
    InvalidCursor,
}

public sealed record DmResult<T>(DmOutcome Outcome, T? Value = default)
{
    public static DmResult<T> Of(DmOutcome outcome) => new(outcome);
}

/// <summary>Alvo para iniciar conversa: o contexto compartilhado que leva ao destinatário (sem userId).</summary>
public sealed record DmTarget(string? Kind, Guid? MatchId, Guid? GroupId, Guid? MemberId, Guid? ReservationId);

public sealed record ConversationRef(Guid Id, string CounterpartName);

public sealed record ConversationListItem(
    Guid Id,
    string CounterpartName,
    DateTimeOffset? LastMessageAt,
    string? Preview,
    bool Unread,
    bool BlockedByMe);

public sealed record DmMessageView(long Id, bool IsMine, string? Text, DateTimeOffset CreatedAt);

public sealed record DmPage(string CounterpartName, bool BlockedByMe, bool CanWrite, IReadOnlyList<DmMessageView> Items, bool HasMore);

/// <summary>
/// Mensagem direta 1:1 (spec 0027, ADR 0031). Iniciar só por contexto compartilhado (organizador de partida,
/// membro de grupo, participante da própria partida do organizador); o destinatário é um id opaco e nenhuma
/// resposta traz <c>userId</c>. Acesso a cada requisição: só os dois da conversa; qualquer outro caso é
/// <see cref="DmOutcome.ConversationNotFound"/>. O envio trava a linha da conversa (<c>FOR NO KEY UPDATE</c>).
/// </summary>
public sealed class DirectMessageUseCases(
    DbContext dbContext,
    IOccurrenceInfoProvider occurrenceInfo,
    IOccurrenceSummaryLookup summaries,
    IGroupMembersLookup groupMembers,
    IReservationParticipantLookup participants,
    IUserDisplayNameLookup displayNames,
    TimeProvider timeProvider)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;
    private const int ListLimit = 50;
    private const int PreviewLength = 80;
    private const string Fallback = "Participante";

    public async Task<DmResult<ConversationRef>> StartAsync(Guid callerId, DmTarget target, CancellationToken cancellationToken)
    {
        if (!IsWellFormed(target))
        {
            return DmResult<ConversationRef>.Of(DmOutcome.InvalidTarget);
        }

        var counterpart = await ResolveTargetAsync(callerId, target, cancellationToken);
        if (counterpart is not { } other)
        {
            return DmResult<ConversationRef>.Of(DmOutcome.TargetNotFound);
        }

        if (other == callerId)
        {
            return DmResult<ConversationRef>.Of(DmOutcome.CannotMessageSelf);
        }

        var (low, high) = Order(callerId, other);
        var now = timeProvider.GetUtcNow();
        var candidate = Guid.NewGuid();

        // Criação idempotente do par sob corrida: ON CONFLICT DO NOTHING e SELECT em outro statement.
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "Conversations" ("Id", "UserLowId", "UserHighId", "CreatedById", "CreatedAt", "LastMessageAt")
            VALUES ({candidate}, {low}, {high}, {callerId}, {now}, NULL)
            ON CONFLICT ("UserLowId", "UserHighId") DO NOTHING
            """,
            cancellationToken);

        var conversationId = await dbContext.Set<Conversation>()
            .AsNoTracking()
            .Where(c => c.UserLowId == low && c.UserHighId == high)
            .Select(c => c.Id)
            .SingleAsync(cancellationToken);

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "ConversationReadStates" ("ConversationId", "UserId", "NoticePending", "LastSeenAt", "LastReadMessageId", "UpdatedAt")
            SELECT {conversationId}, u, false, NULL, 0, {now} FROM unnest(ARRAY[{low}, {high}]) AS u
            ON CONFLICT ("ConversationId", "UserId") DO NOTHING
            """,
            cancellationToken);

        var name = await displayNames.GetDisplayNameAsync(other, cancellationToken) ?? Fallback;
        return new DmResult<ConversationRef>(DmOutcome.Ok, new ConversationRef(conversationId, name));
    }

    public async Task<IReadOnlyList<ConversationListItem>> ListAsync(Guid callerId, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Set<Conversation>()
            .AsNoTracking()
            .Where(c => (c.UserLowId == callerId || c.UserHighId == callerId)
                && (c.LastMessageAt != null || c.CreatedById == callerId))
            .OrderByDescending(c => c.LastMessageAt ?? c.CreatedAt)
            .Take(ListLimit)
            .ToListAsync(cancellationToken);

        var items = new List<ConversationListItem>(rows.Count);
        foreach (var row in rows)
        {
            var other = row.UserLowId == callerId ? row.UserHighId : row.UserLowId;
            var last = await dbContext.Set<ConversationMessage>()
                .AsNoTracking()
                .Where(m => m.ConversationId == row.Id)
                .OrderByDescending(m => m.Id)
                .FirstOrDefaultAsync(cancellationToken);
            var name = await displayNames.GetDisplayNameAsync(other, cancellationToken) ?? Fallback;
            items.Add(new ConversationListItem(
                row.Id,
                name,
                row.LastMessageAt,
                Preview(last?.Text),
                Unread: false,
                BlockedByMe: false));
        }

        return items;
    }

    public async Task<DmResult<DmPage>> ReadAsync(
        Guid callerId,
        Guid conversationId,
        long? after,
        long? before,
        int? limit,
        CancellationToken cancellationToken)
    {
        var conversation = await FindForAsync(callerId, conversationId, cancellationToken);
        if (conversation is null)
        {
            return DmResult<DmPage>.Of(DmOutcome.ConversationNotFound);
        }

        if (after is not null && before is not null)
        {
            return DmResult<DmPage>.Of(DmOutcome.InvalidCursor);
        }

        var take = Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);
        var query = dbContext.Set<ConversationMessage>().AsNoTracking().Where(m => m.ConversationId == conversationId);

        List<ConversationMessage> rows;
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

        var other = conversation.UserLowId == callerId ? conversation.UserHighId : conversation.UserLowId;
        var name = await displayNames.GetDisplayNameAsync(other, cancellationToken) ?? Fallback;
        var items = rows.Select(m => new DmMessageView(m.Id, m.AuthorId == callerId, m.Text, m.CreatedAt)).ToList();

        return new DmResult<DmPage>(DmOutcome.Ok, new DmPage(name, BlockedByMe: false, CanWrite: true, items, hasMore));
    }

    public async Task<DmResult<DmMessageView>> SendAsync(Guid callerId, Guid conversationId, string? text, CancellationToken cancellationToken)
    {
        if (await FindForAsync(callerId, conversationId, cancellationToken) is null)
        {
            return DmResult<DmMessageView>.Of(DmOutcome.ConversationNotFound);
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var locked = await dbContext.Database
            .SqlQuery<int>($"""SELECT 1 AS "Value" FROM "Conversations" WHERE "Id" = {conversationId} FOR NO KEY UPDATE""")
            .ToListAsync(cancellationToken);
        if (locked.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return DmResult<DmMessageView>.Of(DmOutcome.ConversationNotFound);
        }

        var clean = MessageText.Clean(text);
        if (clean is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return DmResult<DmMessageView>.Of(DmOutcome.InvalidMessage);
        }

        var now = timeProvider.GetUtcNow();
        var message = new ConversationMessage { ConversationId = conversationId, AuthorId = callerId, Text = clean, CreatedAt = now };
        dbContext.Set<ConversationMessage>().Add(message);
        await dbContext.SaveChangesAsync(cancellationToken);

        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""UPDATE "Conversations" SET "LastMessageAt" = {now} WHERE "Id" = {conversationId}""",
            cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new DmResult<DmMessageView>(DmOutcome.Ok, new DmMessageView(message.Id, true, message.Text, message.CreatedAt));
    }

    private static bool IsWellFormed(DmTarget target) => target.Kind switch
    {
        "MatchOrganizer" => target.MatchId is not null,
        "GroupMember" => target.GroupId is not null && target.MemberId is not null,
        "MatchParticipant" => target.MatchId is not null && target.ReservationId is not null,
        _ => false,
    };

    private async Task<Guid?> ResolveTargetAsync(Guid callerId, DmTarget target, CancellationToken cancellationToken)
    {
        switch (target.Kind)
        {
            case "MatchOrganizer":
                return (await occurrenceInfo.GetNextOpenAsync(target.MatchId!.Value, cancellationToken))?.OrganizerId;

            case "GroupMember":
                {
                    var members = await groupMembers.GetInvitableMembersAsync(target.GroupId!.Value, callerId, cancellationToken);
                    return members?.FirstOrDefault(m => m.MemberId == target.MemberId!.Value)?.UserId;
                }

            default:
                {
                    var participant = await participants.GetAsync(target.ReservationId!.Value, cancellationToken);
                    if (participant is not { ActiveStatus: not null })
                    {
                        return null;
                    }

                    var found = await summaries.GetAsync([participant.OccurrenceId], cancellationToken);
                    return found.TryGetValue(participant.OccurrenceId, out var summary)
                        && summary.MatchId == target.MatchId!.Value
                        && summary.OrganizerId == callerId
                            ? participant.UserId
                            : null;
                }
        }
    }

    private async Task<Conversation?> FindForAsync(Guid callerId, Guid conversationId, CancellationToken cancellationToken) =>
        await dbContext.Set<Conversation>()
            .AsNoTracking()
            .FirstOrDefaultAsync(
                c => c.Id == conversationId && (c.UserLowId == callerId || c.UserHighId == callerId),
                cancellationToken);

    /// <summary>Ordem do <c>uuid</c> do Postgres (bytes na ordem textual), que o <c>Guid.CompareTo</c> do .NET não segue.</summary>
    public static (Guid Low, Guid High) Order(Guid a, Guid b) =>
        string.CompareOrdinal(a.ToString("N"), b.ToString("N")) < 0 ? (a, b) : (b, a);

    private static string? Preview(string? text) =>
        text is null ? null : text.Length <= PreviewLength ? text : text[..PreviewLength];
}
