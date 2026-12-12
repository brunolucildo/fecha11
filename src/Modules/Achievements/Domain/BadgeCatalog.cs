namespace Fecha11.Modules.Achievements.Domain;

/// <summary>Estatística da spec 0022 que um emblema mede.</summary>
public enum BadgeMetric
{
    Played,
    Organized,
    Streak,
}

/// <summary>Um emblema do catálogo fixo: o critério é <c>métrica &gt;= limite</c>.</summary>
public sealed record BadgeDefinition(string Id, string Name, string Description, string Icon, BadgeMetric Metric, int Threshold);

/// <summary>
/// Catálogo fixo de emblemas (spec 0023, R1; não editável por UI). Os ids são estáveis (gravados em
/// <see cref="UserBadge"/>); mudar o limite de um emblema não revoga quem já o tem.
/// </summary>
public static class BadgeCatalog
{
    public const int MaxIdLength = 50;

    public static IReadOnlyList<BadgeDefinition> All { get; } =
    [
        new("FirstMatch", "1ª partida", "Jogue a sua primeira partida.", "⚽", BadgeMetric.Played, 1),
        new("FiveMatches", "5 partidas", "Jogue 5 partidas.", "🏅", BadgeMetric.Played, 5),
        new("TenMatches", "10 partidas", "Jogue 10 partidas.", "🥉", BadgeMetric.Played, 10),
        new("TwentyFiveMatches", "25 partidas", "Jogue 25 partidas.", "🥇", BadgeMetric.Played, 25),
        new("FirstOrganized", "1ª organizada", "Organize a sua primeira partida e realize-a.", "📋", BadgeMetric.Organized, 1),
        new("FiveOrganized", "5 organizadas", "Organize e realize 5 partidas.", "🎽", BadgeMetric.Organized, 5),
        new("Streak3", "3 em sequência", "Jogue 3 jogos seguidos da mesma partida recorrente.", "🔥", BadgeMetric.Streak, 3),
        new("Streak10", "10 em sequência", "Jogue 10 jogos seguidos da mesma partida recorrente.", "🏆", BadgeMetric.Streak, 10),
    ];

    public static BadgeDefinition? Find(string badgeId) => All.FirstOrDefault(badge => badge.Id == badgeId);
}
