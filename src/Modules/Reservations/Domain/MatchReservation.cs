namespace Fecha11.Modules.Reservations.Domain;

/// <summary>
/// Reserva de um usuário numa ocorrência de partida (spec 0010, `.docs/DATA.md`).
/// <see cref="OccurrenceId"/> e <see cref="UserId"/> são só <see cref="Guid"/>:
/// o módulo Reservations nunca referencia tipos de Matches/Users; os FKs são
/// declarados apenas no host (<c>CrossModuleRelationships</c>, ADR 0008).
/// </summary>
public sealed class MatchReservation
{
    /// <summary>Gerado em código.</summary>
    public Guid Id { get; set; }

    /// <summary>FK lógica → <c>MatchOccurrences.Id</c> (Cascade, declarado no host).</summary>
    public Guid OccurrenceId { get; set; }

    /// <summary>FK lógica → <c>AspNetUsers.Id</c> (Restrict, declarado no host).</summary>
    public Guid UserId { get; set; }

    public MatchReservationStatus Status { get; set; }

    /// <summary>
    /// Pagamento combinado fora do app (spec 0028). Nasce <c>Pending</c> e não muda quando a reserva
    /// é cancelada ou removida (registro histórico); só o organizador altera, em reserva <c>Confirmed</c>.
    /// </summary>
    public ReservationPaymentStatus PaymentStatus { get; set; } = ReservationPaymentStatus.Pending;

    /// <summary>Última vez que o organizador marcou/reverteu o pagamento; <c>null</c> se nunca.</summary>
    public DateTimeOffset? PaymentUpdatedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
