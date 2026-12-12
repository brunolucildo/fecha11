namespace Fecha11.Modules.Notifications.Domain;

/// <summary>
/// Assinatura de Web Push de um dispositivo/navegador (spec 0020). O
/// <see cref="Endpoint"/> é um segredo de capacidade (quem o tem consegue enviar
/// push àquele aparelho): nunca vai para log nem para resposta de API. Único em
/// todo o sistema; se o mesmo navegador passa a outro usuário, a linha troca de
/// dono (upsert). <see cref="UserId"/> é só <see cref="Guid"/>; o FK para
/// <c>AspNetUsers</c> fica no host (ADR 0008).
/// </summary>
public sealed class PushSubscription
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string Endpoint { get; set; } = string.Empty;

    /// <summary>Chave pública do navegador (base64url, 65 bytes decodificados).</summary>
    public string P256dh { get; set; } = string.Empty;

    /// <summary>Segredo de autenticação (base64url, 16 bytes decodificados).</summary>
    public string Auth { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Última vez que o navegador confirmou a assinatura (PUT); base do teto por usuário.</summary>
    public DateTimeOffset LastSeenAt { get; set; }
}
