namespace Fecha11.Modules.Reservations.Domain;

/// <summary>
/// Controle manual de pagamento de uma <see cref="MatchReservation"/> (spec 0028):
/// só o registro do que o organizador informou; o Fecha11 nunca processa dinheiro.
/// Gravado como texto no banco; renomear um valor exige migration.
/// </summary>
public enum ReservationPaymentStatus
{
    Pending = 0,
    Paid = 1,
}
