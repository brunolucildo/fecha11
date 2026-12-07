using Fecha11.Modules.Reservations.Domain;
using Fecha11.Shared.Contracts.Reservations;
using Microsoft.EntityFrameworkCore;

namespace Fecha11.Modules.Reservations.Application;

/// <summary>
/// Implementação de <see cref="IOrganizerReservationInitializer"/> (spec 0010,
/// D4/R12). Só adiciona a reserva <c>Confirmed</c> ao <see cref="DbContext"/>
/// compartilhado; não salva, para entrar na mesma <c>SaveChangesAsync</c> da
/// criação da partida.
/// </summary>
public sealed class OrganizerReservationInitializer(DbContext dbContext, TimeProvider timeProvider)
    : IOrganizerReservationInitializer
{
    public void Add(Guid occurrenceId, Guid organizerId)
    {
        var now = timeProvider.GetUtcNow();

        dbContext.Set<MatchReservation>().Add(new MatchReservation
        {
            Id = Guid.NewGuid(),
            OccurrenceId = occurrenceId,
            UserId = organizerId,
            Status = MatchReservationStatus.Confirmed,
            CreatedAt = now,
            UpdatedAt = now,
        });
    }
}
