namespace Fecha11.Shared.Contracts.Reviews;

/// <summary>Nota agregada de um organizador (spec 0021): média com 1 casa decimal e total de avaliações (≥ 1).</summary>
public sealed record OrganizerRating(decimal Average, int Count);

/// <summary>
/// Nota agregada dos organizadores (spec 0021), implementada pelo módulo
/// Reviews e consumida pelos cards e detalhes de partida (Matches). Uma única
/// consulta agrupada por organizador; lista vazia não consulta o banco;
/// organizador sem avaliações simplesmente não aparece no dicionário.
/// </summary>
public interface IOrganizerRatingLookup
{
    Task<IReadOnlyDictionary<Guid, OrganizerRating>> GetAsync(
        IReadOnlyCollection<Guid> organizerIds,
        CancellationToken cancellationToken);
}
