using Fecha11.Modules.Matches.Domain;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Comparação dos campos compartilhados e congeláveis do <see cref="Match"/> com
/// o valor persistido (0006 R8, 0010 R13, 0014), depois de normalizar o que o
/// salvamento normaliza (trim do nome, UF maiúscula, preço nulo se gratuita):
/// reenviar o mesmo corpo nunca conta como mudança. Compartilhada pela edição
/// de partida única e da série.
/// </summary>
internal static class MatchChangeDetection
{
    public static bool AddressDiffers(
        MatchLocation location,
        string street,
        string neighborhood,
        string city,
        string normalizedState,
        string zipCode) =>
        !string.Equals(location.AddressStreet, street, StringComparison.Ordinal)
        || !string.Equals(location.AddressNeighborhood, neighborhood, StringComparison.Ordinal)
        || !string.Equals(location.AddressCity, city, StringComparison.Ordinal)
        || !string.Equals(location.AddressState, normalizedState, StringComparison.Ordinal)
        || !string.Equals(location.AddressZipCode, zipCode, StringComparison.Ordinal);

    /// <summary>Texto livre mudou de fato: null, vazio e só espaços são equivalentes (spec 0018, R5).</summary>
    public static bool FreeTextDiffers(string? current, string? incoming) =>
        !string.Equals(
            string.IsNullOrWhiteSpace(current) ? string.Empty : current.Trim(),
            string.IsNullOrWhiteSpace(incoming) ? string.Empty : incoming.Trim(),
            StringComparison.Ordinal);

    public static bool FrozenMatchFieldsDiffer(
        Match match,
        string name,
        string sportCategoryId,
        string competitionLevelId,
        int? minAge,
        int? maxAge,
        bool isFree,
        decimal? pricePerParticipant,
        MatchApprovalMode approvalMode) =>
        !string.Equals(match.Name, name.Trim(), StringComparison.Ordinal)
        || !string.Equals(match.SportCategoryId, sportCategoryId, StringComparison.Ordinal)
        || !string.Equals(match.CompetitionLevelId, competitionLevelId, StringComparison.Ordinal)
        || match.MinAge != minAge
        || match.MaxAge != maxAge
        || match.IsFree != isFree
        || match.PricePerParticipant != (isFree ? null : pricePerParticipant)
        || match.ApprovalMode != approvalMode;
}
