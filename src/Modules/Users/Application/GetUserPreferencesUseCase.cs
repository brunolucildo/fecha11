using Fecha11.Modules.Users.Domain;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Users.Application;

/// <summary>
/// Preferências esportivas do próprio usuário (R4 —
/// `.specs/0005-user-profile-preferences.md`). Listas de enum expostas como
/// <see cref="IReadOnlyList{T}"/> de <c>string</c> (nomes do enum) — o
/// contrato JSON usa strings, nunca inteiros (plano, "Armazenamento dos
/// campos de lista"); a tradução enum→string acontece aqui, não no DTO de
/// resposta do controller.
/// </summary>
public sealed record PreferencesResult(
    Guid Id,
    IReadOnlyList<string> PreferredSportCategories,
    IReadOnlyList<string> PreferredCompetitionLevels,
    int? MinPreferredAge,
    int? MaxPreferredAge,
    int? MaxDistanceKm,
    IReadOnlyList<string> AvailableWeekdays,
    IReadOnlyList<string> PreferredTimesOfDay);

/// <summary>
/// Caso de uso de <c>GET /api/v1/me/preferences</c> (R4). Ao contrário de
/// <see cref="GetUserProfileUseCase"/>, nunca devolve <c>null</c>/404: se não
/// existir linha de <see cref="UserPreference"/> ainda (usuário nunca salvou
/// preferências), devolve o resultado com todas as listas vazias e escalares
/// nulos — "sem preferência definida" (plano, "Armazenamento dos campos de
/// lista"). Nunca cria a linha na leitura (só o <c>PUT</c> faz upsert).
/// </summary>
public sealed class GetUserPreferencesUseCase(DbContext dbContext)
{
    public async Task<PreferencesResult> ExecuteAsync(Guid userId, CancellationToken cancellationToken)
    {
        var preference = await dbContext.Set<UserPreference>()
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == userId, cancellationToken);

        return preference is null ? Empty(userId) : ToResult(preference);
    }

    internal static PreferencesResult Empty(Guid userId) => new(
        userId,
        [],
        [],
        null,
        null,
        null,
        [],
        []);

    internal static PreferencesResult ToResult(UserPreference preference) => new(
        preference.Id,
        preference.PreferredSportCategories.Select(c => c.ToString()).ToArray(),
        preference.PreferredCompetitionLevels.Select(c => c.ToString()).ToArray(),
        preference.MinPreferredAge,
        preference.MaxPreferredAge,
        preference.MaxDistanceKm,
        preference.AvailableWeekdays.Select(d => d.ToString()).ToArray(),
        preference.PreferredTimesOfDay.Select(t => t.ToString()).ToArray());
}
