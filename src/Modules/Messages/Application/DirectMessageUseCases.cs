using Fecha11.Modules.Messages.Domain;
using Fecha11.Shared.Contracts.Groups;
using Fecha11.Shared.Contracts.Matches;
using Fecha11.Shared.Contracts.Notifications;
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

    /// <summary>Quem enviou bloqueou a contraparte: informação do próprio chamador, pode ser explícita.</summary>
    BlockedByMe,

    /// <summary>Genérico: o chamador foi bloqueado pela contraparte (nunca revela o motivo).</summary>
    MessageNotSent,

    InvalidReport,
}

public sealed record DmResult<T>(DmOutcome Outcome, T? Value = default)
{
    public static DmResult<T> Of(DmOutcome outcome) => new(outcome);
}

/// <summary>Alvo para iniciar conversa: o contexto compartilhado que leva ao destinatário (sem userId).</summary>
public sealed record DmTarget(string? Kind, Guid? MatchId, Guid? GroupId, Guid? MemberId, Guid? ReservationId);

/// <param name="CounterpartPhotoUrl">
/// Foto pública do outro lado (spec 0034, R10); <c>null</c> sem foto ou quando o outro lado bloqueou o
/// chamador (o avatar volta às iniciais). Nunca traz id de usuário nem a chave do objeto.
/// </param>
public sealed record ConversationRef(Guid Id, string CounterpartName, string? CounterpartPhotoUrl);

public sealed record ConversationListItem(
    Guid Id,
    string CounterpartName,
    string? CounterpartPhotoUrl,
    DateTimeOffset? LastMessageAt,
    string? Preview,
    bool Unread,
    bool BlockedByMe);

public sealed record ReportReceipt(bool Created);

public sealed record DmMessageView(long Id, bool IsMine, string? Text, DateTimeOffset CreatedAt);

public sealed record DmPage(string CounterpartName, string? CounterpartPhotoUrl, bool BlockedByMe, bool CanWrite, IReadOnlyList<DmMessageView> Items, bool HasMore);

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
    IUserPhotoLookup photos,
    INotificationPublisher notificationPublisher,
    TimeProvider timeProvider)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 100;
    private const int ListLimit = 50;
    private const int PreviewLength = 80;
    private const string Fallback = "Participante";
    private static readonly TimeSpan NoticeQuietWindow = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SeenRefresh = TimeSpan.FromSeconds(20);
    private const int UserReportConfigurationLimit = 500;
    private const int EvidenceLimit = 20;
    private static readonly TimeSpan ReportWindow = TimeSpan.FromHours(24);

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
        var photo = await CounterpartPhotoAsync(callerId, other, cancellationToken);
        return new DmResult<ConversationRef>(DmOutcome.Ok, new ConversationRef(conversationId, name, photo));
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

        var others = rows.Select(r => r.UserLowId == callerId ? r.UserHighId : r.UserLowId).ToList();
        var blocked = (await dbContext.Set<UserBlock>().AsNoTracking()
            .Where(b => b.BlockerId == callerId && others.Contains(b.BlockedId))
            .Select(b => b.BlockedId)
            .ToListAsync(cancellationToken)).ToHashSet();

        // Quem me bloqueou: a foto dessa contraparte não é devolvida (o avatar volta às iniciais).
        var blockedMe = (await dbContext.Set<UserBlock>().AsNoTracking()
            .Where(b => b.BlockedId == callerId && others.Contains(b.BlockerId))
            .Select(b => b.BlockerId)
            .ToListAsync(cancellationToken)).ToHashSet();
        var names = await displayNames.GetDisplayNamesAsync(others, cancellationToken);
        var photoUrls = await photos.GetPhotoUrlsAsync(others.Where(o => !blockedMe.Contains(o)).ToList(), cancellationToken);

        var ids = rows.Select(r => r.Id).ToList();
        var lastRead = await dbContext.Set<ConversationReadState>().AsNoTracking()
            .Where(s => s.UserId == callerId && ids.Contains(s.ConversationId))
            .ToDictionaryAsync(s => s.ConversationId, s => s.LastReadMessageId, cancellationToken);
        var lastFromOther = await dbContext.Set<ConversationMessage>().AsNoTracking()
            .Where(m => ids.Contains(m.ConversationId) && m.AuthorId != callerId)
            .GroupBy(m => m.ConversationId)
            .Select(g => new { ConversationId = g.Key, MaxId = g.Max(m => m.Id) })
            .ToDictionaryAsync(g => g.ConversationId, g => g.MaxId, cancellationToken);

        var items = new List<ConversationListItem>(rows.Count);
        foreach (var row in rows)
        {
            var other = row.UserLowId == callerId ? row.UserHighId : row.UserLowId;
            var last = await dbContext.Set<ConversationMessage>()
                .AsNoTracking()
                .Where(m => m.ConversationId == row.Id)
                .OrderByDescending(m => m.Id)
                .FirstOrDefaultAsync(cancellationToken);
            items.Add(new ConversationListItem(
                row.Id,
                names.GetValueOrDefault(other) ?? Fallback,
                photoUrls.GetValueOrDefault(other),
                row.LastMessageAt,
                Preview(last?.Text),
                Unread: lastFromOther.TryGetValue(row.Id, out var maxOther) && maxOther > lastRead.GetValueOrDefault(row.Id),
                BlockedByMe: blocked.Contains(other)));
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

        await MarkSeenAsync(callerId, conversationId, rows.Count == 0 ? 0 : rows.Max(m => m.Id), cancellationToken);

        var other = conversation.UserLowId == callerId ? conversation.UserHighId : conversation.UserLowId;
        var name = await displayNames.GetDisplayNameAsync(other, cancellationToken) ?? Fallback;
        var items = rows.Select(m => new DmMessageView(m.Id, m.AuthorId == callerId, m.Text, m.CreatedAt)).ToList();

        // `canWrite` só reflete o bloqueio feito pelo próprio chamador, nunca o da contraparte (spec 0027, §8).
        var blockedByMe = await dbContext.Set<UserBlock>().AsNoTracking()
            .AnyAsync(b => b.BlockerId == callerId && b.BlockedId == other, cancellationToken);

        var photo = await CounterpartPhotoAsync(callerId, other, cancellationToken);
        return new DmResult<DmPage>(DmOutcome.Ok, new DmPage(name, photo, blockedByMe, CanWrite: !blockedByMe, items, hasMore));
    }

    public async Task<DmResult<DmMessageView>> SendAsync(Guid callerId, Guid conversationId, string? text, CancellationToken cancellationToken)
    {
        var conversation = await FindForAsync(callerId, conversationId, cancellationToken);
        if (conversation is null)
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

        // Sob a trava da conversa (o bloqueio usa a mesma): bloqueio e envio nunca se cruzam.
        var other = conversation.UserLowId == callerId ? conversation.UserHighId : conversation.UserLowId;
        var blocks = await dbContext.Set<UserBlock>().AsNoTracking()
            .Where(b => (b.BlockerId == callerId && b.BlockedId == other) || (b.BlockerId == other && b.BlockedId == callerId))
            .ToListAsync(cancellationToken);
        if (blocks.Any(b => b.BlockerId == callerId))
        {
            await transaction.RollbackAsync(cancellationToken);
            return DmResult<DmMessageView>.Of(DmOutcome.BlockedByMe);
        }

        if (blocks.Count > 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return DmResult<DmMessageView>.Of(DmOutcome.MessageNotSent);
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

        await NotifyAsync(callerId, other, conversationId, now, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new DmResult<DmMessageView>(DmOutcome.Ok, new DmMessageView(message.Id, true, message.Text, message.CreatedAt));
    }

    /// <summary>
    /// Aviso agregado (spec 0027, R9), na mesma transação da mensagem e depois da checagem de bloqueio: o
    /// destinatário passa de "sem aviso" a "avisado" por um <c>UPDATE</c> condicional atômico (e só então
    /// recebe <c>DirectMessage</c>); quem leu a conversa há menos de 30 s não é avisado.
    /// </summary>
    private async Task NotifyAsync(Guid authorId, Guid recipientId, Guid conversationId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "ConversationReadStates" ("ConversationId", "UserId", "NoticePending", "LastSeenAt", "LastReadMessageId", "UpdatedAt")
            VALUES ({conversationId}, {recipientId}, false, NULL, 0, {now})
            ON CONFLICT ("ConversationId", "UserId") DO NOTHING
            """,
            cancellationToken);

        var quietBefore = now - NoticeQuietWindow;
        var toNotify = await dbContext.Database.SqlQuery<Guid>(
            $"""
            UPDATE "ConversationReadStates" SET "NoticePending" = true, "UpdatedAt" = {now}
            WHERE "ConversationId" = {conversationId} AND "UserId" = {recipientId}
              AND NOT "NoticePending" AND ("LastSeenAt" IS NULL OR "LastSeenAt" < {quietBefore})
            RETURNING "UserId" AS "Value"
            """).ToListAsync(cancellationToken);

        foreach (var recipient in toNotify)
        {
            notificationPublisher.Publish(new NotificationRequest(
                NotificationTypes.DirectMessage,
                recipient,
                authorId,
                null,
                null,
                new Dictionary<string, string> { [NotificationDataKeys.ConversationId] = conversationId.ToString() }));
        }
    }

    /// <summary>
    /// Abrir a conversa zera o aviso, marca a leitura e faz <c>LastReadMessageId</c> só avançar (uma página
    /// antiga, com <c>before</c>, não o regride). Um único statement, sem travar a conversa.
    /// </summary>
    private async Task MarkSeenAsync(Guid userId, Guid conversationId, long maxReturnedId, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var stale = now - SeenRefresh;
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"""
            INSERT INTO "ConversationReadStates" AS s ("ConversationId", "UserId", "NoticePending", "LastSeenAt", "LastReadMessageId", "UpdatedAt")
            VALUES ({conversationId}, {userId}, false, {now}, {maxReturnedId}, {now})
            ON CONFLICT ("ConversationId", "UserId") DO UPDATE
              SET "NoticePending" = false,
                  "LastSeenAt" = {now},
                  "LastReadMessageId" = GREATEST(s."LastReadMessageId", {maxReturnedId}),
                  "UpdatedAt" = {now}
              WHERE s."NoticePending" OR s."LastSeenAt" IS NULL OR s."LastSeenAt" < {stale} OR s."LastReadMessageId" < {maxReturnedId}
            """,
            cancellationToken);
    }

    /// <summary>
    /// Bloqueia (<paramref name="block"/>) ou desbloqueia a contraparte. Trava a linha da conversa (a mesma do
    /// envio), então depois que a chamada responde nenhuma mensagem do bloqueado é confirmada. Idempotente.
    /// </summary>
    public async Task<DmOutcome> SetBlockAsync(Guid callerId, Guid conversationId, bool block, CancellationToken cancellationToken)
    {
        var conversation = await FindForAsync(callerId, conversationId, cancellationToken);
        if (conversation is null)
        {
            return DmOutcome.ConversationNotFound;
        }

        var other = conversation.UserLowId == callerId ? conversation.UserHighId : conversation.UserLowId;
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var locked = await dbContext.Database
            .SqlQuery<int>($"""SELECT 1 AS "Value" FROM "Conversations" WHERE "Id" = {conversationId} FOR NO KEY UPDATE""")
            .ToListAsync(cancellationToken);
        if (locked.Count == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return DmOutcome.ConversationNotFound;
        }

        if (block)
        {
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO "UserBlocks" ("BlockerId", "BlockedId", "CreatedAt")
                VALUES ({callerId}, {other}, {timeProvider.GetUtcNow()})
                ON CONFLICT ("BlockerId", "BlockedId") DO NOTHING
                """,
                cancellationToken);
        }
        else
        {
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"""DELETE FROM "UserBlocks" WHERE "BlockerId" = {callerId} AND "BlockedId" = {other}""",
                cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return DmOutcome.Ok;
    }

    /// <summary>
    /// Denuncia a conversa (spec 0027, R6): grava um <c>UserReport</c> com a cópia das últimas mensagens como
    /// evidência (autor <c>reporter</c>/<c>reported</c>, sem nomes nem ids). Dentro de 24 h da última denúncia do
    /// mesmo autor nesta conversa, não grava outra (idempotente). Nada disso é devolvido nem logado.
    /// </summary>
    public async Task<DmResult<ReportReceipt>> ReportAsync(Guid callerId, Guid conversationId, string? reason, CancellationToken cancellationToken)
    {
        var conversation = await FindForAsync(callerId, conversationId, cancellationToken);
        if (conversation is null)
        {
            return DmResult<ReportReceipt>.Of(DmOutcome.ConversationNotFound);
        }

        string? cleanReason = null;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            cleanReason = MessageText.Clean(reason, UserReportConfigurationLimit);
            if (cleanReason is null)
            {
                return DmResult<ReportReceipt>.Of(DmOutcome.InvalidReport);
            }
        }

        var now = timeProvider.GetUtcNow();
        var windowStart = now - ReportWindow;
        var already = await dbContext.Set<UserReport>().AsNoTracking()
            .AnyAsync(r => r.ReporterId == callerId && r.ConversationId == conversationId && r.CreatedAt > windowStart, cancellationToken);
        if (already)
        {
            return new DmResult<ReportReceipt>(DmOutcome.Ok, new ReportReceipt(false));
        }

        var reported = conversation.UserLowId == callerId ? conversation.UserHighId : conversation.UserLowId;
        var recent = await dbContext.Set<ConversationMessage>().AsNoTracking()
            .Where(m => m.ConversationId == conversationId)
            .OrderByDescending(m => m.Id)
            .Take(EvidenceLimit)
            .ToListAsync(cancellationToken);
        var evidence = recent
            .OrderBy(m => m.Id)
            .Select(m => new { author = m.AuthorId == callerId ? "reporter" : "reported", text = m.Text, createdAt = m.CreatedAt })
            .ToList();

        dbContext.Set<UserReport>().Add(new UserReport
        {
            Id = Guid.NewGuid(),
            ReporterId = callerId,
            ReportedUserId = reported,
            TargetType = "Conversation",
            ConversationId = conversationId,
            Reason = cleanReason,
            EvidenceJson = System.Text.Json.JsonSerializer.Serialize(evidence),
            CreatedAt = now,
        });
        await dbContext.SaveChangesAsync(cancellationToken);

        return new DmResult<ReportReceipt>(DmOutcome.Ok, new ReportReceipt(true));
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

    /// <summary>Foto pública da contraparte, ou <c>null</c> se ela me bloqueou ou não tem foto (spec 0034, R10).</summary>
    private async Task<string?> CounterpartPhotoAsync(Guid callerId, Guid other, CancellationToken cancellationToken)
    {
        var blockedMe = await dbContext.Set<UserBlock>().AsNoTracking()
            .AnyAsync(b => b.BlockerId == other && b.BlockedId == callerId, cancellationToken);
        if (blockedMe)
        {
            return null;
        }

        var urls = await photos.GetPhotoUrlsAsync([other], cancellationToken);
        return urls.GetValueOrDefault(other);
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
