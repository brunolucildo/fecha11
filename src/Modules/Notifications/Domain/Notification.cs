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
}
