namespace Fecha11.Modules.Users.Domain;

/// <summary>
/// Nível de competição preferido (spec 0005, fatia 2 — "Preferências
/// esportivas", R4). Enum <strong>local ao módulo Users</strong> — mesma
/// ressalva de <see cref="SportCategory"/>: não é a futura entidade do módulo
/// Matches (spec 0006).
/// </summary>
public enum CompetitionLevel
{
    Recreativo,
    Rachao,
    Campeonato,
}
