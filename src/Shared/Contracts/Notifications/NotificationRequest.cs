namespace Fecha11.Shared.Contracts.Notifications;

/// <summary>
/// Pedido de notificação in-app (spec 0018). Só ids e dados não pessoais:
/// nomes e textos são resolvidos na leitura, nunca gravados.
/// </summary>
/// <param name="Type">Um valor de <see cref="NotificationTypes"/>.</param>
/// <param name="RecipientUserId">Quem recebe a notificação.</param>
/// <param name="ActorUserId">Quem causou o evento; <c>null</c> quando é o sistema. Destinatário igual ao ator é ignorado.</param>
/// <param name="MatchId">Partida relacionada.</param>
/// <param name="OccurrenceId">Ocorrência relacionada (em série, a representante).</param>
/// <param name="Data">Fatos não pessoais e não recuperáveis depois (ex.: <see cref="NotificationDataKeys.OccurrenceCount"/>).</param>
/// <param name="DedupeKey">
/// Chave de deduplicação (até 128): se já existe notificação do mesmo destinatário e tipo com essa chave, o
/// pedido é ignorado (ex.: um convite de grupo repetido não notifica de novo; spec 0024).
/// </param>
public sealed record NotificationRequest(
    string Type,
    Guid RecipientUserId,
    Guid? ActorUserId,
    Guid? MatchId,
    Guid? OccurrenceId,
    IReadOnlyDictionary<string, string>? Data,
    string? DedupeKey = null);
