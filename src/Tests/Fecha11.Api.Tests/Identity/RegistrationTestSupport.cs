using System.Collections.Concurrent;
using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Achievements.Domain;
using Fecha11.Modules.Chat.Domain;
using Fecha11.Modules.Groups.Domain;
using Fecha11.Modules.Messages.Domain;
using Fecha11.Modules.Notifications.Domain;
using Fecha11.Modules.Reservations.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Fecha11.Api.Tests.Identity;

/// <summary>
/// Fábrica de teste que captura TODO log emitido pela aplicação (todos os
/// níveis, todas as categorias) em memória, para provar R8 (senha nunca em
/// log). Usa o Postgres real do Docker, como os demais testes de integração.
/// </summary>
public sealed class CapturingRegistrationFactory : WebApplicationFactory<Program>
{
    public CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Servidor de polling do Hangfire desligado nos testes (plano 0002,
        // Fatia 2): os jobs ficam enfileirados e são executados diretamente
        // via DI quando o teste precisar do efeito.
        builder.UseSetting("Hangfire:StartServer", "false");

        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(LogLevel.Trace);
            logging.AddProvider(Logs);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            Logs.Dispose();
        }
    }
}

/// <summary>Provider que guarda cada linha de log (mensagem formatada, estado estruturado, exceção e escopos) em memória.</summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _entries = new();

    public IReadOnlyList<string> Entries => _entries.ToArray();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, _entries);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<string> entries) : ILogger
    {
        public IDisposable BeginScope<TState>(TState state) where TState : notnull
        {
            entries.Enqueue($"[scope {category}] {state}");
            return NoopScope.Instance;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            entries.Enqueue(
                $"{logLevel} {category}: {formatter(state, exception)} | state={state} | exception={exception}");
        }

        private sealed class NoopScope : IDisposable
        {
            public static readonly NoopScope Instance = new();

            public void Dispose()
            {
            }
        }
    }
}

/// <summary>Limpeza dos usuários criados pelos testes (o perfil some por cascata, FK ON DELETE CASCADE).</summary>
public static class RegistrationTestCleanup
{
    public static async Task DeleteUsersAsync(WebApplicationFactory<Program> factory, params string[] emails)
    {
        var normalized = emails.Select(email => email.ToUpperInvariant()).ToArray();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Fecha11DbContext>();

        var users = await db.Users
            .Where(user => normalized.Contains(user.NormalizedUserName))
            .ToListAsync();

        // Reservas e notificações dos usuários (FK Restrict para AspNetUsers) são apagadas antes dos usuários.
        var userIds = users.Select(user => user.Id).ToArray();
        await db.Set<MatchReservation>()
            .Where(reservation => userIds.Contains(reservation.UserId))
            .ExecuteDeleteAsync();
        await db.Set<Notification>()
            .Where(notification => userIds.Contains(notification.UserId))
            .ExecuteDeleteAsync();
        await db.Set<UserBadge>()
            .Where(badge => userIds.Contains(badge.UserId))
            .ExecuteDeleteAsync();
        await db.Set<Fecha11.Modules.Subscriptions.Domain.OrganizerSubscription>()
            .Where(subscription => userIds.Contains(subscription.UserId))
            .ExecuteDeleteAsync();
        // Mensagens diretas: conversas (a cascata leva mensagens e estados), bloqueios e denúncias do usuário.
        await db.Set<UserReport>()
            .Where(report => userIds.Contains(report.ReporterId) || userIds.Contains(report.ReportedUserId))
            .ExecuteDeleteAsync();
        await db.Set<UserBlock>()
            .Where(block => userIds.Contains(block.BlockerId) || userIds.Contains(block.BlockedId))
            .ExecuteDeleteAsync();
        await db.Set<Conversation>()
            .Where(conversation => userIds.Contains(conversation.UserLowId) || userIds.Contains(conversation.UserHighId))
            .ExecuteDeleteAsync();
        await db.Set<ChatMessage>()
            .Where(message => userIds.Contains(message.AuthorId))
            .ExecuteDeleteAsync();
        await db.Set<ChatReadState>()
            .Where(state => userIds.Contains(state.UserId))
            .ExecuteDeleteAsync();
        // Grupos criados pelos usuários (a cascata leva as associações) e depois as participações em grupos de outros.
        await db.Set<Group>()
            .Where(group => userIds.Contains(group.CreatorId))
            .ExecuteDeleteAsync();
        await db.Set<GroupMember>()
            .Where(member => userIds.Contains(member.UserId))
            .ExecuteDeleteAsync();

        db.Users.RemoveRange(users);
        await db.SaveChangesAsync();
    }
}
