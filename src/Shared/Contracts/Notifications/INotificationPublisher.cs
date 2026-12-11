namespace Fecha11.Shared.Contracts.Notifications;

/// <summary>
/// Contrato público (ADR 0003/0008) para os módulos de negócio publicarem
/// notificações in-app sem referenciar o módulo Notifications. Implementado por
/// Notifications, registrado em <c>AddNotificationsModule()</c>.
/// </summary>
public interface INotificationPublisher
{
    /// <summary>
    /// Adiciona a notificação ao <c>DbContext</c> compartilhado, <b>sem salvar</b>:
    /// quem chama grava na mesma transação do evento de negócio. Ignora
    /// destinatário igual ao ator e descarta duplicatas pendentes no mesmo
    /// <c>SaveChanges</c> (mesmo destinatário, tipo, partida e ocorrência).
    /// </summary>
    void Publish(NotificationRequest request);
}
