namespace Fecha11.Modules.Users.Domain;

/// <summary>
/// Preferências esportivas do usuário (módulo Users, spec 0005 — fatia 2,
/// R4). Relação 1–1 por chave compartilhada com <see cref="UserProfile"/>
/// (mesmo <see cref="Guid"/>, <c>ValueGeneratedNever</c>) — ao contrário de
/// <see cref="UserProfile"/>, não há garantia de que toda linha exista: o
/// <c>GET</c>/<c>PUT</c> de <c>/api/v1/me/preferences</c> fazem upsert (plano,
/// "Contratos de dados" — "Armazenamento dos campos de lista"); a ausência de
/// linha significa "sem preferência definida ainda", nunca é criada na
/// leitura.
///
/// Os campos de lista são mapeados como <em>primitive collection</em> do EF
/// Core 10, cada um com <c>.ElementType().HasConversion&lt;string&gt;()</c>
/// (coluna <c>text[]</c>, nomes do enum — não <c>integer[]</c>, para não
/// acoplar o dado gravado à ordem numérica do enum) — ver
/// <c>UserPreferenceConfiguration</c>. Todas são <c>NOT NULL</c> com default
/// <c>'{}'</c>: vazio, nunca <c>null</c>.
/// </summary>
public sealed class UserPreference
{
    public Guid Id { get; set; }

    public List<SportCategory> PreferredSportCategories { get; set; } = [];

    public List<CompetitionLevel> PreferredCompetitionLevels { get; set; } = [];

    /// <summary>Faixa etária preferida (nulo = sem preferência); limite de sanidade 0–120 se presente.</summary>
    public int? MinPreferredAge { get; set; }

    /// <summary>Se ambos presentes, <c>Min &lt;= Max</c> (validado no caso de uso).</summary>
    public int? MaxPreferredAge { get; set; }

    /// <summary>Distância máxima preferida, em km; se presente, 1–500 (limite de sanidade).</summary>
    public int? MaxDistanceKm { get; set; }

    /// <summary>Reaproveita o enum nativo do .NET — não inventa um novo (plano, "Decisões e premissas").</summary>
    public List<DayOfWeek> AvailableWeekdays { get; set; } = [];

    public List<TimeOfDay> PreferredTimesOfDay { get; set; } = [];
}
