namespace Fecha11.Shared.Geography;

/// <summary>
/// Lista fechada das 27 UFs brasileiras (nova constante, spec 0006) — usada
/// para validar <c>MatchLocation.AddressState</c> (módulo Matches) sem violar
/// a regra de dependência entre módulos (ADR 0003/0007): como a mesma lista é
/// usada por <c>UserProfile.AddressState</c> (módulo Users, spec 0005) e por
/// <c>MatchLocation.AddressState</c> (módulo Matches, spec 0006), ela mora em
/// <c>Fecha11.Shared</c>, nunca dentro de um dos dois módulos. Migrar o
/// módulo Users para consumir esta mesma constante fica fora do escopo desta
/// spec (ele já tem sua própria lista, funcionando, na branch da spec 0005).
/// </summary>
public static class BrazilianStates
{
    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "AC", "AL", "AP", "AM", "BA", "CE", "DF", "ES", "GO",
        "MA", "MT", "MS", "MG", "PA", "PB", "PR", "PE", "PI",
        "RJ", "RN", "RS", "RO", "RR", "SC", "SP", "SE", "TO",
    };
}
