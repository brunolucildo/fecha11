namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// A partida (a "série" — R2, spec 0006): atributos compartilhados por todas
/// as ocorrências da série quando a recorrência (P1) existir. Capacidade e
/// vagas moram em <see cref="MatchOccurrence"/>, não aqui (ADR 0010). A capa
/// (spec 0015, ADR 0023) são três colunas: origem, chave do objeto no storage
/// e <c>place_id</c> do Google; <c>None</c> mantém o fallback da marca (R7, 0006).
/// </summary>
public sealed class Match
{
    /// <summary>Gerado em código (<see cref="Guid.NewGuid"/>), não pelo banco.</summary>
    public Guid Id { get; set; }

    /// <summary>
    /// FK → <c>AspNetUsers.Id</c> (módulo Identity), declarada só pelo host em
    /// <c>CrossModuleRelationships.cs</c> (ADR 0008) — sempre o claim do JWT
    /// do chamador, nunca um campo aceito no body (R2, R10).
    /// </summary>
    public Guid OrganizerId { get; set; }

    /// <summary>Gravado com <c>Trim()</c>; mínimo 3 caracteres após o trim.</summary>
    public required string Name { get; set; }

    public string? Description { get; set; }

    /// <summary>
    /// FK → <see cref="SportCategory"/> (mesmo módulo). Existência validada
    /// por consulta ao banco, depois das validações puras e antes da
    /// geocodificação.
    /// </summary>
    public required string SportCategoryId { get; set; }

    /// <summary>FK → <see cref="CompetitionLevel"/> (mesmo módulo), mesma ordem de validação.</summary>
    public required string CompetitionLevelId { get; set; }

    public int? MinAge { get; set; }

    public int? MaxAge { get; set; }

    public bool IsFree { get; set; }

    /// <summary><c>null</c> se <see cref="IsFree"/>; senão <c>&gt; 0</c>, <c>&lt;= 100000</c>, no máximo 2 casas decimais (R3).</summary>
    public decimal? PricePerParticipant { get; set; }

    /// <summary>Sem default — ausência/valor inválido é <c>400</c> (R6).</summary>
    public MatchApprovalMode ApprovalMode { get; set; }

    public string? AdditionalInstructions { get; set; }

    public MatchStatus Status { get; set; } = MatchStatus.Active;

    /// <summary>Origem da capa; <see cref="MatchCoverImageSource.None"/> = fallback da marca.</summary>
    public MatchCoverImageSource CoverImageSource { get; set; } = MatchCoverImageSource.None;

    /// <summary>Caminho do objeto no bucket; só com <see cref="MatchCoverImageSource.Upload"/>.</summary>
    public string? CoverImageKey { get; set; }

    /// <summary><c>place_id</c> do Google; só com <see cref="MatchCoverImageSource.GooglePlace"/>.</summary>
    public string? CoverPlaceId { get; set; }

    /// <summary>
    /// <c>true</c> depois que a foto do Google virou capa desta partida (spec 0015): o direito de usar
    /// "Usar imagem do local" é de <b>uma vez por partida</b> e não volta se a capa for trocada ou removida.
    /// Falha ou local sem foto não consomem o direito.
    /// </summary>
    public bool PlaceImageUsed { get; set; }

    /// <summary>
    /// Código curto único do link compartilhável (spec 0038): 8 símbolos de
    /// <see cref="ShareCodeGenerator.Alphabet"/>. Nasce aleatório; a criação
    /// reatribui após checar colisão.
    /// </summary>
    public string ShareCode { get; set; } = ShareCodeGenerator.Generate();

    /// <summary><see cref="TimeProvider.GetUtcNow"/> no momento da criação.</summary>
    public DateTimeOffset CreatedAt { get; set; }
}
