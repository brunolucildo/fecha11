namespace Fecha11.Shared.Contracts.Matches;

/// <summary>
/// Resultado de <see cref="IOccurrenceInfoProvider.GetNextOpenAsync"/> (spec 0025). <c>OrganizerId</c> é de uso
/// interno entre módulos, nunca serializado em resposta HTTP.
/// </summary>
public sealed record NextOpenOccurrence(Guid OrganizerId, OccurrenceInfo? Occurrence);
