using Fecha11.Modules.Identity.Domain;
using Hangfire;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Identity.Infrastructure.EmailSending;

/// <summary>
/// Job assíncrono (R1 — spec 0004) enfileirado pelo
/// <c>RequestPasswordResetUseCase</c> quando a conta existe. Mesmo padrão
/// exato de <see cref="SendVerificationEmailJob"/>: recebe só
/// <paramref name="userId"/> como argumento — o token de redefinição é
/// gerado dentro da execução (nunca no enfileiramento), senão ficaria em
/// texto plano na própria tabela de argumentos do Hangfire, visível a quem
/// tiver acesso ao Postgres.
/// </summary>
[AutomaticRetry(Attempts = 3)]
public sealed class SendPasswordResetEmailJob(
    UserManager<ApplicationUser> userManager,
    IPasswordResetEmailSender emailSender,
    IConfiguration configuration,
    ILogger<SendPasswordResetEmailJob> logger)
{
    public async Task ExecuteAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await userManager.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            // Não é PII — só o id. Não esperado em uso normal (o usuário
            // existia no momento do enfileiramento, no RequestPasswordResetUseCase).
            logger.LogWarning("SendPasswordResetEmailJob: usuário {UserId} não encontrado.", userId);
            return;
        }

        // Token do provider "Default" do Identity (TokenLifespan configurado
        // em `IdentityModuleExtensions` para 1h), gerado via
        // `GeneratePasswordResetTokenAsync`. Vem em Base64 padrão
        // (`Convert.ToBase64String`, ver `DataProtectorTokenProvider.GenerateAsync`)
        // — reembrulhado em Base64Url para ir seguro numa query string (mesma
        // técnica de `SendVerificationEmailJob`/`ConfirmEmailUseCase`).
        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var encodedToken = WebEncoders.Base64UrlEncode(Convert.FromBase64String(token));

        var frontendUrl = configuration["FRONTEND_URL"] ?? "http://localhost:3000";
        var link = $"{frontendUrl}/redefinir-senha?userId={user.Id}&token={Uri.EscapeDataString(encodedToken)}";

        await emailSender.SendAsync(user.Email!, link, cancellationToken);

        // Nunca logar o token nem o link completo (R8 da spec 0003/plano desta spec, "Contratos de dados").
        logger.LogInformation("E-mail de redefinição de senha enviado para o usuário {UserId}.", user.Id);
    }
}
