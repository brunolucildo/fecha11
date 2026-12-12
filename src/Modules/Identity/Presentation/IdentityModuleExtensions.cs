using Fecha11.Modules.Identity.Application;
using Fecha11.Modules.Identity.Domain;
using Fecha11.Modules.Identity.Infrastructure;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Fecha11.Modules.Identity.Infrastructure.Authorization;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Fecha11.Shared.Authorization;
using Fecha11.Shared.Contracts.Users;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Fecha11.Modules.Identity.Presentation;

public static class IdentityModuleExtensions
{
    /// <summary>
    /// Nome do provider de token nomeado para confirmação de e-mail (R4/R5/R6
    /// — <see cref="EmailConfirmationTokenProvider{TUser}"/>), separado dos
    /// providers padrão do Identity para não se confundir com o futuro
    /// provider de recuperação de senha (spec 0004).
    /// </summary>
    private const string EmailConfirmationTokenProviderName = "EmailConfirmation";

    /// <summary>
    /// Registra o Identity do módulo. Retorna <see cref="IdentityBuilder"/>
    /// (não <see cref="IServiceCollection"/>) porque quem chama ainda precisa
    /// encadear <c>.AddEntityFrameworkStores&lt;Fecha11DbContext&gt;()</c> —
    /// só o host conhece o <c>DbContext</c> concreto (ADR 0007/0008). Por
    /// isso, em <c>Program.cs</c>, esta chamada é uma instrução própria,
    /// separada da cadeia fluente dos demais módulos.
    /// </summary>
    public static IdentityBuilder AddIdentityModule(this IServiceCollection services)
    {
        // Token de confirmação de e-mail válido por 24h (R4/R5, plano da spec
        // 0002) — provider nomeado próprio, configurado abaixo.
        services.Configure<EmailConfirmationTokenProviderOptions>(options =>
            options.TokenLifespan = TimeSpan.FromHours(24));

        // Limite de 1 reenvio a cada 60s por e-mail normalizado (R6) —
        // complementar ao rate limit por IP de `Program.cs`.
        services.AddSingleton<ResendVerificationThrottle>();

        // Token de redefinição de senha (R1/R3 — spec 0004) válido por 1h,
        // mais curto que as 24h da confirmação de e-mail por ser mais
        // sensível (plano, "Decisões"). Configura o provider "Default" do
        // Identity (usado por `GeneratePasswordResetTokenAsync`/
        // `ResetPasswordAsync` sem nome explícito) — não cria um provider
        // nomeado próprio, diferente do de confirmação de e-mail acima: o
        // "Default" não é usado por mais nada no projeto.
        services.Configure<DataProtectionTokenProviderOptions>(options =>
            options.TokenLifespan = TimeSpan.FromHours(1));

        // Limite de 1 pedido de redefinição a cada 60s por e-mail
        // normalizado (R2 — spec 0004) — complementar ao rate limit por IP
        // de `Program.cs`, mesmo padrão de `ResendVerificationThrottle`.
        services.AddSingleton<ForgotPasswordThrottle>();

        // Registro explícito no container de DI (bug crítico do ciclo 1 de
        // correção): o servidor real do Hangfire (`AddHangfireServer`)
        // resolve o job pelo `JobActivator`/DI, não via `ActivatorUtilities`
        // (que os testes usam, contornando o DI e mascarando a ausência
        // deste registro) — sem isso, falha em produção com
        // `MissingMethodException` por não achar construtor sem parâmetros.
        // `Scoped`: o Hangfire cria um escopo por execução de job, e as
        // dependências do job (`UserManager<ApplicationUser>`) já são
        // `Scoped` pelo próprio Identity.
        services.AddScoped<SendVerificationEmailJob>();

        // Mesmo motivo acima (registro explícito para o DI do Hangfire
        // real), agora para o job de redefinição de senha (R1 — spec 0004).
        services.AddScoped<SendPasswordResetEmailJob>();

        // Casos de uso (Application) consumidos pelo AuthController, fino por
        // design — controller gordo era item do ciclo de revisão do Advisor
        // (`.docs/DEVELOPMENT.md`, "controllers são finos"). Scoped: todos
        // dependem de UserManager<ApplicationUser> e/ou DbContext, ambos
        // Scoped.
        services.AddScoped<RegisterUserUseCase>();
        services.AddScoped<ConfirmEmailUseCase>();
        services.AddScoped<ResendVerificationUseCase>();
        services.AddScoped<LoginUseCase>();
        services.AddScoped<GetCurrentUserUseCase>();
        services.AddScoped<RefreshSessionUseCase>();
        services.AddScoped<LogoutUseCase>();
        services.AddScoped<RequestPasswordResetUseCase>();

        // Lookup de e-mail entregável para o módulo Notifications (spec 0019).
        services.AddScoped<IUserEmailLookup, UserEmailLookup>();
        services.AddScoped<IUserExistenceLookup, UserExistenceLookup>();

        // Busca de conta verificada por e-mail exato e verificação em lote para o módulo Groups (spec 0024).
        services.AddScoped<UserAccountLookup>();
        services.AddScoped<IUserIdByEmailLookup>(sp => sp.GetRequiredService<UserAccountLookup>());
        services.AddScoped<IUserVerificationLookup>(sp => sp.GetRequiredService<UserAccountLookup>());

        // Revogação em massa de refresh tokens por usuário (R7 — spec 0004,
        // Fatia 2), compartilhada por ResetPasswordUseCase e
        // ChangePasswordUseCase. Scoped: depende de DbContext (Scoped).
        services.AddScoped<RefreshTokenRevoker>();
        services.AddScoped<ResetPasswordUseCase>();

        // Troca de senha autenticada (R5, R6, R7 caminho de troca — spec
        // 0004, Fatia 3). Scoped: depende de UserManager<ApplicationUser> e
        // DbContext (ambos Scoped).
        services.AddScoped<ChangePasswordUseCase>();

        // Emissão de JWT (ADR 0009, spec 0003): sem estado próprio além da
        // IOptions<JwtOptions> injetada — Singleton, não Scoped (não há
        // dependência Scoped nem captive dependency aqui).
        services.AddSingleton<JwtTokenGenerator>();

        // Cache de graça da rotação do refresh token (ADR 0009, item 5,
        // Fatia 2): IMemoryCache nativo, sem pacote novo. Singleton — o
        // IMemoryCache por trás já é thread-safe, sem dependência Scoped.
        services.AddMemoryCache();
        services.AddSingleton<RefreshTokenRotationCache>();

        // Gate de acesso para conta não verificada (R7): policy com nome
        // compartilhado em `Fecha11.Shared` (a spec 0003 reaproveita a mesma
        // constante), handler que checa `EmailConfirmed` via `UserManager`, e
        // o `IAuthorizationMiddlewareResultHandler` default substituído por
        // um que devolve Problem Details na falha desta policy.
        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.EmailVerified, policy => policy.Requirements.Add(new EmailVerifiedRequirement()));
        // Scoped (não Singleton): depende de `UserManager<ApplicationUser>`,
        // que é Scoped — um handler Singleton capturaria o `UserManager` da
        // primeira requisição para sempre (captive dependency).
        services.AddScoped<IAuthorizationHandler, EmailVerifiedHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, ProblemDetailsAuthorizationMiddlewareResultHandler>();

        return services
            .AddIdentityCore<ApplicationUser>(options =>
            {
                // `RequireUniqueEmail` + `UserName == Email` (ver
                // RegisterUserUseCase) é o que torna a unicidade de e-mail
                // real no índice único de `NormalizedUserName` —
                // `NormalizedEmail` não é único por padrão no Identity
                // (ADR 0008).
                options.User.RequireUniqueEmail = true;

                // `AllowedUserNameCharacters` padrão do Identity
                // (`a-zA-Z0-9-._@+`) recusa e-mails válidos (apóstrofo,
                // acentos e outros caracteres não-ASCII) — como `UserName`
                // é sempre igual a `Email`, a validação de formato de e-mail
                // já é feita pelo `[EmailAddress]` do `RegisterRequest`
                // (bug do ciclo de revisão do Advisor). `null` (não
                // `string.Empty`) é intencional: `UserValidator` só pula a
                // checagem de caracteres quando a propriedade é `!= null` —
                // uma string vazia reprovaria todo e qualquer `UserName`.
                options.User.AllowedUserNameCharacters = null!;

                options.Password.RequiredLength = 8;

                options.Tokens.EmailConfirmationTokenProvider = EmailConfirmationTokenProviderName;
            })
            .AddDefaultTokenProviders()
            .AddErrorDescriber<ErrorDescriberPtBr>()
            .AddTokenProvider<EmailConfirmationTokenProvider<ApplicationUser>>(EmailConfirmationTokenProviderName);
    }
}
