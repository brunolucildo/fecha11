namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// Contador mensal de chamadas à Places API (spec 0015). Uma linha por mês de
/// cobrança do Google (<see cref="Period"/>, <c>yyyy-MM</c> no fuso do Pacífico) e por tipo de
/// chamada (<see cref="Kind"/>): <c>search</c>, <c>details</c> e <c>photo</c>. Só conta; não guarda
/// endereço, usuário nem resposta do Google.
/// </summary>
public sealed class PlacesApiUsage
{
    public required string Period { get; set; }

    public required string Kind { get; set; }

    public int Calls { get; set; }
}
