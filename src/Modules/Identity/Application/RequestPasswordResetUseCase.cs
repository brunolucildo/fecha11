using System.Diagnostics;
using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Hangfire;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Identity.Application;

/// <summary>
/// Caso de uso de "esqueci minha senha" (R1, R2 —
/// `.specs/0004-password-recovery-change.md`). Mesmo padrão de
/// <see cref="ResendVerificationUseCase"/>: controller fino, este caso de uso
/// faz toda a orquestração; o controller sempre responde <c>202</c>,
/// independente do que ele fizer internamente.
///
/// Nunca retorna nenhuma informação sobre o estado da conta (R2 — nenhuma
/// branch pode vazar informação diferente para quem chama), inclusive quanto
/// ao tempo de resposta: completa sempre até um piso fixo de 200ms antes de
/// retornar, em qualquer branch (plano, "Decisões" — achado I2 do Advisor),
/// já que o caminho "e-mail existe" faz uma escrita e um enfileiramento a
/// mais que os demais, uma diferença de tempo mensurável por amostragem.
///
/// Gira o <c>SecurityStamp</c> antes de enfileirar o job, invalidando
/// qualquer link de redefinição anterior ainda não usado (R4). Não importa o
/// estado de <c>EmailConfirmed</c> (decisão B2, confirmada pelo Bruno): uma
/// conta existente recebe o e-mail de redefinição normalmente mesmo que
/// ainda não tenha confirmado o e-mail — uma redefinição bem-sucedida também
/// confirma o e-mail (<c>ResetPasswordUseCase</c>, Fatia 2), já que receber e
/// usar o link prova posse do e-mail tanto quanto o link de verificação.
/// </summary>
public sealed class RequestPasswordResetUseCase(
    UserManager<ApplicationUser> userManager,
    IBackgroundJobClient backgroundJobClient,
    ForgotPasswordThrottle forgotPasswordThrottle,
    ILogger<RequestPasswordResetUseCase> logger)
{
    private static readonly TimeSpan MinimumResponseTime = TimeSpan.FromMilliseconds(200);

    public async Task ExecuteAsync(string? email, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        try
        {
            if (string.IsNullOrWhiteSpace(email) || forgotPasswordThrottle.ShouldThrottle(email))
            {
                return;
            }

            var user = await userManager.FindByEmailAsync(email);
            if (user is null)
            {
                return;
            }

            try
            {
                await userManager.UpdateSecurityStampAsync(user);
                backgroundJobClient.Enqueue<SendPasswordResetEmailJob>(
                    job => job.ExecuteAsync(user.Id, CancellationToken.None));
            }
            catch (Exception exception)
            {
                // R2: uma falha aqui (ex.: erro transitório de banco) nunca
                // pode escapar e virar 500 — o único branch observável
                // externamente é sempre 202, igual a todos os outros. Sem
                // PII no log: nenhum e-mail, senha ou token, nem o id do
                // usuário (o próprio achado desta falha).
                logger.LogError(exception, "Falha ao processar um pedido de redefinição de senha.");
            }
        }
        finally
        {
            // Piso fixo de 200ms (plano, "Decisões" — achado I2 do Advisor):
            // folga generosa sobre o custo real (poucos ms localmente), sem
            // precisar ser exato ("delay equivalente", não "idêntico ao
            // bit" — spec, seção 9). Em TODOS os branches, inclusive o do
            // throttle, para não vazar informação pelo tempo de resposta.
            //
            // CancellationToken.None (não o da requisição): este delay é um
            // disfarce contra inferência por timing, não uma operação a
            // cancelar — se o cliente desconectar, o piso continua valendo.
            var elapsed = stopwatch.Elapsed;
            if (elapsed < MinimumResponseTime)
            {
                await Task.Delay(MinimumResponseTime - elapsed, CancellationToken.None);
            }
        }
    }
}
