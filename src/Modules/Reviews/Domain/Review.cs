namespace Fecha11.Modules.Reviews.Domain;

/// <summary>
/// Avaliação de uma ocorrência por quem jogou (spec 0021). Uma por
/// (<see cref="OccurrenceId"/>, <see cref="AuthorId"/>); reenviar atualiza.
/// <see cref="OrganizerId"/> é copiado da partida no primeiro envio (o
/// organizador nunca muda) para a média ser uma agregação simples, sem junção
/// entre módulos. Os três ids são só <see cref="Guid"/>: os FKs para
/// <c>AspNetUsers</c> e <c>MatchOccurrences</c> ficam no host
/// (<c>CrossModuleRelationships</c>, ADR 0008), todos <c>Restrict</c>.
/// <see cref="Comment"/> é privado: só o organizador avaliado (sem o autor) e o
/// próprio autor o leem; nunca vai para log.
/// </summary>
public sealed class Review
{
    public Guid Id { get; set; }

    public Guid OccurrenceId { get; set; }

    public Guid AuthorId { get; set; }

    public Guid OrganizerId { get; set; }

    /// <summary>Nota de 1 a 5 (check no banco).</summary>
    public short Rating { get; set; }

    /// <summary>Texto livre higienizado, até 500 caracteres; <c>null</c> sem comentário.</summary>
    public string? Comment { get; set; }

    /// <summary>Primeiro envio; nunca sobrescrito (base da janela de 7 dias de edição).</summary>
    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
