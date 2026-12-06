namespace Fecha11.Modules.Identity.Domain;

/// <summary>
/// Refresh token opaco (nunca um JWT) usado para renovar a sessão sem exigir
/// login de novo (ADR 0009, spec 0003). O login cria a primeira linha de cada
/// família (<c>LoginUseCase</c>); a rotação (<c>RefreshSessionUseCase</c>)
/// cria as linhas seguintes, herdando <c>FamilyId</c>/<c>ExpiresAt</c>, e
/// detecta reuso/revoga a família inteira quando necessário.
/// </summary>
public sealed class RefreshToken
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    /// <summary>
    /// Agrupa toda a cadeia de rotação nascida do mesmo login. O primeiro
    /// token de uma família usa <c>FamilyId == Id</c> (ADR 0009) — é sempre o
    /// caso nesta fatia, já que só o login cria tokens.
    /// </summary>
    public Guid FamilyId { get; set; }

    /// <summary>
    /// SHA-256 do token opaco em texto puro (<see cref="Infrastructure.Authentication.RefreshTokenHasher"/>).
    /// O valor em texto puro nunca é persistido — mesmo princípio já usado
    /// para senha (ADR 0009).
    /// </summary>
    public string TokenHash { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Absoluto por família: 30 dias desde o login que criou a família, nunca
    /// estendido a cada rotação (ADR 0009) — uma sessão usada todo dia não
    /// vira uma sessão eterna.
    /// </summary>
    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    /// <summary>
    /// Só para auditoria/depuração (ADR 0009) — a lógica de rotação da
    /// Fatia 2 não "segue a cadeia" a partir deste campo.
    /// </summary>
    public string? ReplacedByTokenHash { get; set; }
}
