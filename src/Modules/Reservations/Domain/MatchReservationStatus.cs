namespace Fecha11.Modules.Reservations.Domain;

/// <summary>
/// Estado de uma <see cref="MatchReservation"/> (spec 0010). Gravado como
/// texto no banco (<c>HasConversion&lt;string&gt;()</c>); o índice único
/// parcial depende dos nomes <c>Pending</c> e <c>Confirmed</c>, então
/// renomear um valor exige migration.
/// </summary>
public enum MatchReservationStatus
{
    Pending,
    Confirmed,
    Rejected,
    Cancelled,
    Removed,
    Waitlisted,
}
