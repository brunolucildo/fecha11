namespace Fecha11.Modules.Messages.Domain;

/// <summary>
/// Conversa 1:1 (spec 0027, ADR 0031). O par é guardado ordenado (<see cref="UserLowId"/> &lt; <see cref="UserHighId"/>,
/// na ordem do <c>uuid</c> do Postgres) e é único: iniciar de novo devolve a mesma conversa.
/// </summary>
public sealed class Conversation
{
    public Guid Id { get; set; }

    public Guid UserLowId { get; set; }

    public Guid UserHighId { get; set; }

    /// <summary>Quem iniciou; vê a conversa vazia na lista (a contraparte só a vê após a primeira mensagem).</summary>
    public Guid CreatedById { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Instante da última mensagem; <c>null</c> enquanto vazia.</summary>
    public DateTimeOffset? LastMessageAt { get; set; }
}

/// <summary>Mensagem da conversa. <see cref="Id"/> (identity) é o cursor; <see cref="Text"/> nulo = removida.</summary>
public sealed class ConversationMessage
{
    public long Id { get; set; }

    public Guid ConversationId { get; set; }

    public Guid AuthorId { get; set; }

    public string? Text { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Estado de leitura por (conversa, usuário): aviso agregado e não lidas.</summary>
public sealed class ConversationReadState
{
    public Guid ConversationId { get; set; }

    public Guid UserId { get; set; }

    public bool NoticePending { get; set; }

    public DateTimeOffset? LastSeenAt { get; set; }

    public long LastReadMessageId { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Bloqueio de um usuário por outro (spec 0027, R4/R5).</summary>
public sealed class UserBlock
{
    public Guid BlockerId { get; set; }

    public Guid BlockedId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// Denúncia (spec 0027, R6). Dono provisório: Messages (ADR 0031); <see cref="TargetType"/> e
/// <see cref="ConversationId"/> nulo deixam espaço para partida depois. <see cref="EvidenceJson"/> guarda a
/// cópia das últimas mensagens no momento da denúncia e nunca sai em resposta nem em log.
/// </summary>
public sealed class UserReport
{
    public Guid Id { get; set; }

    public Guid ReporterId { get; set; }

    public Guid ReportedUserId { get; set; }

    public string TargetType { get; set; } = "Conversation";

    /// <summary>Sem FK: a evidência sobrevive à conversa.</summary>
    public Guid? ConversationId { get; set; }

    public string? Reason { get; set; }

    public string EvidenceJson { get; set; } = "[]";

    public DateTimeOffset CreatedAt { get; set; }
}
