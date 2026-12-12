namespace Fecha11.Modules.Notifications.Domain;

/// <summary>
/// Notificação in-app (spec 0018). O banco guarda só ids e dados não pessoais
/// em <see cref="PayloadJson"/>; texto e link são renderizados na leitura.
/// <see cref="UserId"/> é só <see cref="Guid"/>: o FK para <c>AspNetUsers</c>
/// fica no host (<c>CrossModuleRelationships</c>, ADR 0008).
/// </summary>
public sealed class Notification
{
    public Guid Id { get; set; }

    /// <summary>Destinatário (FK lógica → <c>AspNetUsers.Id</c>, Restrict, declarado no host).</summary>
    public Guid UserId { get; set; }

    /// <summary>Texto livre (extensível), um valor de <c>NotificationTypes</c>.</summary>
    public string Type { get; set; } = string.Empty;

    public string PayloadJson { get; set; } = "{}";

    /// <summary>Chave de idempotência dos jobs (ex.: lembrete); <c>null</c> nos gatilhos de negócio.</summary>
    public string? DedupeKey { get; set; }

    public DateTimeOffset? ReadAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Estado do envio por e-mail (outbox, spec 0019); <see cref="NotificationEmailStatus.None"/> nas linhas legadas.</summary>
    public NotificationEmailStatus EmailStatus { get; set; }

    /// <summary>Tentativas de envio já reivindicadas pelo job de e-mail.</summary>
    public short EmailAttempts { get; set; }

    /// <summary>Quando o job reivindicou o item (<see cref="NotificationEmailStatus.Sending"/>); base da detecção de órfãos.</summary>
    public DateTimeOffset? EmailClaimedAt { get; set; }

    /// <summary>Não reenviar antes deste instante (espera entre tentativas).</summary>
    public DateTimeOffset? EmailNextAttemptAt { get; set; }

    public DateTimeOffset? EmailSentAt { get; set; }

    /// <summary>Estado do envio por push (outbox, spec 0020); <see cref="NotificationPushStatus.None"/> nas linhas legadas.</summary>
    public NotificationPushStatus PushStatus { get; set; }

    /// <summary>Tentativas de envio já reivindicadas pelo job de push.</summary>
    public short PushAttempts { get; set; }

    /// <summary>Quando o job reivindicou o item (<see cref="NotificationPushStatus.Sending"/>); base da detecção de órfãos.</summary>
    public DateTimeOffset? PushClaimedAt { get; set; }

    /// <summary>Não reenviar antes deste instante (espera entre tentativas).</summary>
    public DateTimeOffset? PushNextAttemptAt { get; set; }

    public DateTimeOffset? PushSentAt { get; set; }
}
