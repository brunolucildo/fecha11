namespace Fecha11.Shared.Contracts.Subscriptions;

/// <summary>
/// Contrato público (ADR 0003/0008) da assinatura do organizador (spec 0029): o módulo Matches o usa para o
/// limite de partidas e para o destaque na busca, sem referenciar o módulo Subscriptions. Implementado por
/// Subscriptions. Com o provedor de cobrança desligado (<see cref="IsEnabled"/> falso, o padrão em produção até
/// existir meio real de pagar) o limite e o destaque não se aplicam.
/// </summary>
public interface IOrganizerSubscriptionLookup
{
    /// <summary>Há provedor de cobrança ligado; só então o limite e o destaque valem.</summary>
    bool IsEnabled { get; }

    /// <summary>Limite de partidas ativas de quem não tem direito ao benefício (<c>Billing:FreeActiveMatchLimit</c>, padrão 3).</summary>
    int FreeActiveMatchLimit { get; }

    /// <summary>O usuário tem direito aos benefícios agora (assinatura vigente, com a carência configurada).</summary>
    Task<bool> IsEntitledAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Todos os usuários com direito agora (para priorizar na busca); vazio com o provedor desligado.</summary>
    Task<IReadOnlyList<Guid>> GetEntitledUserIdsAsync(CancellationToken cancellationToken);
}
