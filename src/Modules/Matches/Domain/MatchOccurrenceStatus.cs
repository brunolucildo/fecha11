namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// Status próprio da ocorrência, independente do status da partida (ADR 0010,
/// `.docs/DATA.md`) — necessário desde já para que specs futuras (0007 R1,
/// 0010 R1/R2, 0014 R5) possam filtrar ocorrências canceladas sem depender só
/// de <see cref="Domain.MatchStatus"/>. Default <see cref="Active"/>;
/// <see cref="Cancelled"/> gravado na mesma <c>SaveChangesAsync</c> que
/// cancela a partida (R9, fatia 2).
/// </summary>
public enum MatchOccurrenceStatus
{
    Active,
    Cancelled,
}
