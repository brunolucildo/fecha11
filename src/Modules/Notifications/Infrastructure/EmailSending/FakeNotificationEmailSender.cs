using System.Collections.Concurrent;

namespace Fecha11.Modules.Notifications.Infrastructure.EmailSending;

/// <summary>E-mail capturado pelo <see cref="FakeNotificationEmailSender"/>.</summary>
public sealed record SentNotificationEmail(string To, string Subject, string HtmlBody, string TextBody);

/// <summary>
/// Fake de desenvolvimento e testes (spec 0019) — registrado só em
/// <c>Development</c>. Guarda em memória os e-mails "enviados" por destinatário
/// normalizado; <see cref="FailWith"/> faz o próximo envio falhar, para os
/// testes de falha isolada.
/// </summary>
public sealed class FakeNotificationEmailSender : INotificationEmailSender
{
    private readonly ConcurrentDictionary<string, ConcurrentQueue<SentNotificationEmail>> _sentByRecipient = new();

    /// <summary>Quando definido, todo envio lança esta exceção em vez de ser capturado.</summary>
    public Func<string, NotificationEmailSendException?>? FailWith { get; set; }

    public Task SendAsync(string toEmail, string subject, string htmlBody, string textBody, CancellationToken cancellationToken)
    {
        if (FailWith?.Invoke(toEmail) is { } failure)
        {
            throw failure;
        }

        _sentByRecipient
            .GetOrAdd(Normalize(toEmail), _ => new ConcurrentQueue<SentNotificationEmail>())
            .Enqueue(new SentNotificationEmail(toEmail, subject, htmlBody, textBody));
        return Task.CompletedTask;
    }

    /// <summary>Último e-mail capturado para o destinatário, se houver.</summary>
    public bool TryGetLast(string to, out SentNotificationEmail email)
    {
        if (_sentByRecipient.TryGetValue(Normalize(to), out var queue) && queue.LastOrDefault() is { } last)
        {
            email = last;
            return true;
        }

        email = new SentNotificationEmail(string.Empty, string.Empty, string.Empty, string.Empty);
        return false;
    }

    /// <summary>Todos os e-mails capturados para o destinatário, em ordem de envio.</summary>
    public IReadOnlyList<SentNotificationEmail> GetAll(string to) =>
        _sentByRecipient.TryGetValue(Normalize(to), out var queue) ? queue.ToArray() : [];

    private static string Normalize(string email) => email.Trim().ToUpperInvariant();
}
