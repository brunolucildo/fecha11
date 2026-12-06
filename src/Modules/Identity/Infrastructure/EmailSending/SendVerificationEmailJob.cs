using Fecha11.Modules.Identity.Domain;
using Hangfire;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Identity.Infrastructure.EmailSending;

/// <summary>
/// Job assíncrono (R4) enfileirado pelo <c>AuthController</c> depois do
/// commit da transação de cadastro (R1) e, de novo, no reenvio (R6). Recebe
/// só <paramref name="userId"/>-like <see cref="Guid"/> como argumento — o
/// token é gerado dentro da execução (nunca no enfileiramento), senão
/// ficaria em texto plano na própria tabela de argumentos do Hangfire,
/// visível a quem tiver acesso ao Postgres.
/// </summary>
[AutomaticRetry(Attempts = 3)]
public sealed class SendVerificationEmailJob(
    UserManager<ApplicationUser> userManager,
    IVerificationEmailSender emailSender,
    IConfiguration configuration,
    ILogger<SendVerificationEmailJob> logger)
{
    public async Task ExecuteAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            // Não é PII — só o id. Não esperado em uso normal (o usuário
            // acabou de ser criado ou já existia para o reenvio).
            logger.LogWarning("SendVerificationEmailJob: usuário {UserId} não encontrado.", userId);
            return;
        }

        // O token do Identity vem em Base64 padrão (`Convert.ToBase64String`,
        // ver `DataProtectorTokenProvider.GenerateAsync`) — reembrulhado em
        // Base64Url para ir seguro numa query string (plano, "Decisões").
        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        var encodedToken = WebEncoders.Base64UrlEncode(Convert.FromBase64String(token));

        var frontendUrl = configuration["FRONTEND_URL"] ?? "http://localhost:3000";
        var link = $"{frontendUrl}/confirmar-email?userId={user.Id}&token={Uri.EscapeDataString(encodedToken)}";

        await emailSender.SendAsync(user.Email!, link, cancellationToken);

        // Nunca logar o token nem o link completo (R8/plano, "Decisões").
        logger.LogInformation("E-mail de verificação enviado para o usuário {UserId}.", user.Id);
    }
}
