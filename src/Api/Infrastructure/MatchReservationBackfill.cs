namespace Fecha11.Api.Infrastructure;

/// <summary>
/// SQL do backfill da migration <c>AddMatchReservations</c> (spec 0010, R12):
/// cria a reserva <c>Confirmed</c> do organizador nas ocorrências que já
/// existiam antes da spec e recalcula <c>ConfirmedCount</c>. Mora numa
/// constante pública para os testes de integração a executarem diretamente
/// (inclusive 2x, para provar a idempotência).
///
/// Idempotente: só insere para o organizador que ainda não tem reserva ativa
/// (<c>Pending</c>/<c>Confirmed</c>) na ocorrência (<c>NOT EXISTS</c>), e
/// <c>ON CONFLICT DO NOTHING</c> (sem alvo) cobre a corrida com o índice único
/// parcial. O contador é sempre recalculado pela contagem real.
/// </summary>
public static class MatchReservationBackfill
{
    public const string Sql = """
        INSERT INTO "MatchReservations" ("Id", "OccurrenceId", "UserId", "Status", "CreatedAt", "UpdatedAt")
        SELECT gen_random_uuid(), o."Id", m."OrganizerId", 'Confirmed', now(), now()
        FROM "MatchOccurrences" o
        JOIN "Matches" m ON m."Id" = o."MatchId"
        WHERE NOT EXISTS (
            SELECT 1
            FROM "MatchReservations" r
            WHERE r."OccurrenceId" = o."Id"
              AND r."UserId" = m."OrganizerId"
              AND r."Status" IN ('Pending', 'Confirmed'))
        ON CONFLICT DO NOTHING;

        UPDATE "MatchOccurrences" o
        SET "ConfirmedCount" = (
            SELECT COUNT(*)
            FROM "MatchReservations" r
            WHERE r."OccurrenceId" = o."Id"
              AND r."Status" = 'Confirmed');
        """;
}
