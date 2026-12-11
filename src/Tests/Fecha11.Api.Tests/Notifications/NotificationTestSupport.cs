

using System.Net.Http.Headers;
using System.Text.Json;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Matches.Domain;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Users.Domain;
using Fecha11.Shared.Contracts.Notifications;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Fecha11.Api.Tests.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using static Fecha11.Api.Tests.Identity.VerificationTestHelpers;

namespace Fecha11.Api.Tests.Notifications;

/// <summary>
/// Host de integração da spec 0018: Development, Hangfire sem servidor e três
/// variações opcionais: relógio fixo (<paramref name="timeProvider"/>),
/// antecedência do lembrete (<c>Notifications:ReminderLeadHours</c>) e um
/// <see cref="INotificationPublisher"/> defeituoso que grava uma notificação
/// com destinatário inexistente (FK 23503), para provar a atomicidade.
/// Captura os logs (inclui os comandos SQL do EF em <see cref="Logs"/>).
/// </summary>
public sealed class NotificationTestFactory(
    TimeProvider? timeProvider = null,
    string? reminderLeadHours = null,
    bool faultyPublisher = false) : WebApplicationFactory<Program>
{
    /// <summary>Todas as linhas de log; o EF registra cada comando SQL como "Executed DbCommand" (com o texto).</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("Hangfire:StartServer", "false");
        builder.UseSetting("JWT_SIGNING_KEY", DefaultTestJwtSigningKey);
        builder.UseSetting("GOOGLE_MAPS_API_KEY", DefaultTestGoogleMapsApiKey);

        if (reminderLeadHours is not null)
        {
            builder.UseSetting("Notifications:ReminderLeadHours", reminderLeadHours);
        }

        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(LogLevel.Information);
            logging.AddProvider(Logs);
        });

        builder.ConfigureTestServices(services =>
        {
            if (timeProvider is not null)
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton(timeProvider);
            }

            if (faultyPublisher)
            {
                services.RemoveAll<INotificationPublisher>();
                services.AddScoped<INotificationPublisher, FaultyNotificationPublisher>();
            }
        });
    }
}

/// <summary>
/// Publicador defeituoso: adiciona uma notificação para um usuário que não
/// existe, o que faz o <c>SaveChanges</c> falhar com violação de FK (23503).
/// Usado só para provar que a operação de negócio é revertida junto.
/// </summary>
public sealed class FaultyNotificationPublisher(DbContext dbContext) : INotificationPublisher
{
    public void Publish(NotificationRequest request)
    {
        dbContext.Set<Notification>().Add(new Notification
        {
            Id = Guid.NewGuid(),
            UserId = Guid.NewGuid(),
            Type = request.Type,
            PayloadJson = "{}",
            CreatedAt = DateTimeOffset.UtcNow,
        });
    }
}

/// <summary>Helpers compartilhados pelos testes de notificações (spec 0018).</summary>
internal static class NotificationTestSupport
{
    internal const string FeedPath = "/api/v1/me/notifications";
    internal const string UnreadCountPath = "/api/v1/me/notifications/unread-count";

    /// <summary>Registro lido direto do banco (sem tracking), com payload já desserializado.</summary>
    internal sealed record Row(
        Guid Id,
        Guid UserId,
        string Type,
        IReadOnlyDictionary<string, string> Payload,
        string? DedupeKey,
        DateTimeOffset? ReadAt,
        DateTimeOffset CreatedAt);

    internal static Task<HttpResponseMessage> GetAsync(HttpClient client, string path, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request);
    }

    internal static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return client.SendAsync(request);
    }

    internal static async Task<JsonDocument> GetJsonAsync(HttpClient client, string path, string token)
    {
        using var response = await GetAsync(client, path, token);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }

    internal static Row ToRow(Fecha11.Modules.Notifications.Domain.Notification entity) => new(
        entity.Id,
        entity.UserId,
        entity.Type,
        JsonSerializer.Deserialize<Dictionary<string, string>>(entity.PayloadJson) ?? [],
        entity.DedupeKey,
        entity.ReadAt,
        entity.CreatedAt);

    /// <summary>Todas as notificações de um usuário, da mais antiga para a mais nova.</summary>
    internal static async Task<List<Row>> ReadForUserAsync(WebApplicationFactory<Program> factory, Guid userId, string? type = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var rows = await db.Set<Notification>()
            .AsNoTracking()
            .Where(n => n.UserId == userId && (type == null || n.Type == type))
            .OrderBy(n => n.CreatedAt)
            .ThenBy(n => n.Id)
            .ToListAsync();
        return rows.Select(ToRow).ToList();
    }

    /// <summary>Contagem de notificações de um tipo para um usuário (ou de todos os tipos, se nulo).</summary>
    internal static async Task<int> CountAsync(WebApplicationFactory<Program> factory, Guid userId, string? type = null) =>
        (await ReadForUserAsync(factory, userId, type)).Count;

    /// <summary>Notificações de um tipo para todos os usuários informados.</summary>
    internal static async Task<List<Row>> ReadForUsersAsync(
        WebApplicationFactory<Program> factory,
        IEnumerable<Guid> userIds,
        string type)
    {
        var ids = userIds.ToList();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        var rows = await db.Set<Notification>()
            .AsNoTracking()
            .Where(n => ids.Contains(n.UserId) && n.Type == type)
            .ToListAsync();
        return rows.Select(ToRow).ToList();
    }

    /// <summary>Insere notificação direto no banco (fixture de leitura/renderização).</summary>
    internal static async Task<Guid> InsertNotificationAsync(
        WebApplicationFactory<Program> factory,
        Guid userId,
        string type,
        IReadOnlyDictionary<string, string>? payload = null,
        DateTimeOffset? createdAt = null,
        DateTimeOffset? readAt = null,
        string? dedupeKey = null)
    {
        var id = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        db.Set<Notification>().Add(new Notification
        {
            Id = id,
            UserId = userId,
            Type = type,
            PayloadJson = JsonSerializer.Serialize(payload ?? new Dictionary<string, string>()),
            DedupeKey = dedupeKey,
            ReadAt = readAt,
            CreatedAt = createdAt ?? DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        return id;
    }

    /// <summary>Sobrescreve o nome completo do perfil (para testar o formato curto e o fallback).</summary>
    internal static async Task SetFullNameAsync(WebApplicationFactory<Program> factory, Guid userId, string fullName)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<UserProfile>()
            .Where(profile => profile.Id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(profile => profile.FullName, fullName));
    }

    internal static async Task SetMatchNameAsync(WebApplicationFactory<Program> factory, Guid matchId, string name)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<Match>()
            .Where(match => match.Id == matchId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(match => match.Name, name));
    }

    internal static async Task<Guid> FirstOccurrenceIdAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(o => o.MatchId == matchId)
            .OrderBy(o => o.StartsAt)
            .Select(o => o.Id)
            .FirstAsync();
    }

    internal static async Task<List<Guid>> OccurrenceIdsAsync(WebApplicationFactory<Program> factory, Guid matchId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        return await db.Set<MatchOccurrence>()
            .AsNoTracking()
            .Where(o => o.MatchId == matchId)
            .OrderBy(o => o.StartsAt)
            .Select(o => o.Id)
            .ToListAsync();
    }

    /// <summary>Remove as notificações de um conjunto de usuários (limpeza extra, além da do helper de usuários).</summary>
    internal static async Task DeleteForUsersAsync(WebApplicationFactory<Program> factory, IEnumerable<Guid> userIds)
    {
        var ids = userIds.ToArray();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<Notification>()
            .Where(n => ids.Contains(n.UserId))
            .ExecuteDeleteAsync();
    }

    /// <summary>Limpeza de partidas criadas por organizadores de teste (FK Restrict nas reservas).</summary>
    internal static async Task DeleteMatchesOfAsync(WebApplicationFactory<Program> factory, IEnumerable<Guid> organizerIds)
    {
        var ids = organizerIds.ToArray();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();
        await db.Set<Match>()
            .Where(match => ids.Contains(match.OrganizerId))
            .ExecuteDeleteAsync();
    }
}
