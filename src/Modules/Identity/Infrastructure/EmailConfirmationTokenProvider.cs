using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fecha11.Modules.Identity.Infrastructure;

/// <summary>
/// Opções do provider nomeado "EmailConfirmation" (plano da spec 0002,
/// Fatia 2): token de 24h, separado do provider padrão do Identity para não
/// se confundir com o futuro provider de recuperação de senha (spec 0004) —
/// ambos derivariam do mesmo <c>SecurityStamp</c> se usassem o mesmo
/// provider, então um nome próprio evita misturar os dois fluxos.
/// </summary>
public sealed class EmailConfirmationTokenProviderOptions : DataProtectionTokenProviderOptions;

/// <summary>
/// Provider nomeado usado só para
/// <c>GenerateEmailConfirmationTokenAsync</c>/<c>ConfirmEmailAsync</c>
/// (R4/R5/R6). Registrado em
/// <see cref="Presentation.IdentityModuleExtensions.AddIdentityModule"/> com
/// <c>TokenLifespan = 24h</c>.
/// </summary>
public sealed class EmailConfirmationTokenProvider<TUser> : DataProtectorTokenProvider<TUser>
    where TUser : class
{
    public EmailConfirmationTokenProvider(
        IDataProtectionProvider dataProtectionProvider,
        IOptions<EmailConfirmationTokenProviderOptions> options,
        ILogger<DataProtectorTokenProvider<TUser>> logger)
        : base(dataProtectionProvider, options, logger)
    {
    }
}
