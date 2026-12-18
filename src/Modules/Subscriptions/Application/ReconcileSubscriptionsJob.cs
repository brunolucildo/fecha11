using Hangfire;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Subscriptions.Application;

/// <summary>
/// Job recorrente (spec 0029, A8) que reconcilia com o gateway as assinaturas cujo período venceu sem notícia,
/// aplicando o estado real (encerrada, renovada...). O direito ao benefício já expira por prazo sem este job;
/// ele só traz o estado e o aviso de falha de pagamento de volta ao dia.
/// </summary>
[AutomaticRetry(Attempts = 3)]
public sealed class ReconcileSubscriptionsJob(SubscriptionUseCases useCases, ILogger<ReconcileSubscriptionsJob> logger)
{
    public async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var result = await useCases.ReconcileAsync(cancellationToken);
        logger.LogInformation("ReconcileSubscriptionsJob concluído: {ChangedCount} assinaturas atualizadas, {FailedCount} falhas de consulta ao gateway.",
            result.Changed,
            result.Failed);
    }
}
