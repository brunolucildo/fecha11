namespace Fecha11.Modules.Chat.Domain;

/// <summary>
/// Mensagem do chat de uma ocorrência (spec 0026, ADR 0030). <see cref="Id"/> (identity) é o cursor de
/// paginação/polling: como o envio trava a ocorrência, a ordem do <c>Id</c> segue a ordem de confirmação.
/// <see cref="Text"/> nulo = mensagem removida (obrigação da futura anonimização de conta).
/// </summary>
public sealed class ChatMessage
{
    public long Id { get; set; }

    /// <summary>FK lógica para <c>MatchOccurrences.Id</c>, declarada só no host.</summary>
    public Guid OccurrenceId { get; set; }

    /// <summary>FK lógica para <c>AspNetUsers.Id</c>, declarada só no host. Nunca sai em resposta HTTP.</summary>
    public Guid AuthorId { get; set; }

    public string? Text { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// Estado de leitura por (ocorrência, usuário) para o aviso agregado (spec 0026, D5): <see cref="NoticePending"/>
/// indica que o usuário já foi avisado de mensagens novas e ainda não abriu o chat.
/// </summary>
public sealed class ChatReadState
{
    public Guid OccurrenceId { get; set; }

    public Guid UserId { get; set; }

    public bool NoticePending { get; set; }

    public DateTimeOffset? LastSeenAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
