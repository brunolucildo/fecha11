namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// A entidade "de verdade" da ocorrência (uma data/horário específico de uma
/// <see cref="Match"/>) — preparada para recorrência futura (P1) mesmo
/// existindo só uma por <see cref="Match"/> nesta spec (`.docs/DATA.md`).
/// Capacidade e vagas moram aqui, não em <see cref="Match"/> (ADR 0010).
/// </summary>
public sealed class MatchOccurrence
{
    /// <summary>Gerado em código.</summary>
    public Guid Id { get; set; }

    /// <summary>FK → <see cref="Match"/> (mesmo módulo), <c>DeleteBehavior.Cascade</c>: ocorrência não existe sem a partida.</summary>
    public Guid MatchId { get; set; }

    /// <summary>
    /// Deve ser futuro (<c>&gt; TimeProvider.GetUtcNow()</c> no momento da
    /// criação/edição); normalizado para UTC antes de persistir (R4).
    /// </summary>
    public DateTimeOffset StartsAt { get; set; }

    /// <summary>Deve ser <c>&gt; StartsAt</c>; mesma normalização UTC.</summary>
    public DateTimeOffset EndsAt { get; set; }

    /// <summary><c>&gt; 0</c>, teto de sanidade <c>&lt;= 1000</c>.</summary>
    public int TotalCapacity { get; set; }

    /// <summary><c>&gt; 0</c>, <c>&lt;= TotalCapacity</c>.</summary>
    public int MinimumPlayers { get; set; }

    /// <summary>
    /// Número de reservas <c>Confirmed</c> da ocorrência (spec 0010, D1/D8).
    /// Só muda pelo contrato <c>IOccurrenceSeatGate</c> (fatia 1b) e, na
    /// criação, por <c>CreateMatchUseCase</c> (organizador = 1). <c>CHECK</c>
    /// no banco: <c>0 &lt;= ConfirmedCount &lt;= TotalCapacity</c>.
    /// </summary>
    public int ConfirmedCount { get; set; }

    /// <summary>Status próprio, independente de <see cref="Match.Status"/> (ADR 0010).</summary>
    public MatchOccurrenceStatus Status { get; set; } = MatchOccurrenceStatus.Active;
}
