namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// Nível de competição (dado de referência seedado — R1, spec 0006). Mesmo
/// desenho de <see cref="SportCategory"/>: <c>Id</c> ∈
/// <c>{"Recreativo", "Rachao", "Campeonato"}</c> (mesma grafia do enum local
/// de 0005, incluindo <c>Rachao</c> sem til), <c>Name</c> ∈
/// <c>{"Recreativo", "Rachão", "Campeonato"}</c> (com acentuação correta para
/// exibição, já que <c>Name</c> nunca precisou casar com o enum de 0005).
/// </summary>
public sealed class CompetitionLevel
{
    public required string Id { get; set; }

    public required string Name { get; set; }
}
