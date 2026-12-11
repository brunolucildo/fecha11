using System.Text.Json;

namespace Fecha11.Modules.Notifications.Application;

/// <summary>Chaves e leitura tolerante do payload (só ids e dados não pessoais).</summary>
internal static class NotificationPayload
{
    public const string MatchId = "matchId";
    public const string OccurrenceId = "occurrenceId";
    public const string ActorUserId = "actorUserId";

    public static Dictionary<string, string> Parse(string payloadJson)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(payloadJson) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static Guid? GetGuid(IReadOnlyDictionary<string, string> payload, string key) =>
        payload.TryGetValue(key, out var raw) && Guid.TryParse(raw, out var id) ? id : null;
}
