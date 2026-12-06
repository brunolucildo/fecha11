using System.Net.Http.Headers;
using System.Threading.RateLimiting;
using Fecha11.Api.Infrastructure;
using Microsoft.AspNetCore.DataProtection;
using Fecha11.Modules.Administration.Presentation;
using Fecha11.Modules.Discovery.Presentation;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Fecha11.Modules.Identity.Infrastructure;
using Fecha11.Modules.Identity.Presentation;
using Fecha11.Modules.Matches.Presentation;
using Fecha11.Modules.Media.Presentation;
using Fecha11.Modules.Notifications.Presentation;
using Fecha11.Modules.Reservations.Presentation;
using Fecha11.Modules.Users.Presentation;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

// `AddControllers()` só descobre controllers do assembly de entrada por
// padrão — sem `AddApplicationPart`, os controllers do módulo Identity (e de
// qualquer módulo futuro) não aparecem (404 silencioso).
builder.Services.AddControllers()
    .AddApplicationPart(typeof(IdentityModuleExtensions).Assembly);
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

// Problem Details (RFC 7807) para toda a API, conforme `.docs/API.md`/`.docs/DEVELOPMENT.md`.
builder.Services.AddProblemDetails();

// CORS liberado para o front local (Next.js, porta padrão 3000) só em
// desenvolvimento — decisão da Fatia 3 (health-check de ponta a ponta),
// `.plans/0001-project-foundation-plan.md`.
const string DevelopmentCorsPolicy = "DevelopmentCors";
builder.Services.AddCors(options =>
{
    options.AddPolicy(DevelopmentCorsPolicy, policy =>
        policy.WithOrigins("http://localhost:3000")
            .AllowAnyHeader()
            .AllowAnyMethod());
});

builder.Services.AddDbContext<Fecha11DbContext>(options =>
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("Fecha11Db"),
        npgsqlOptions => npgsqlOptions.UseNetTopologySuite()));

// Os módulos (Identity, Users) nunca referenciam `Fecha11.Api` (ADR 0007),
// então nunca conhecem o `Fecha11DbContext` concreto — só o `DbContext`
// abstrato do EF Core. Esta linha expõe a mesma instância (escopo por
// requisição) também pelo tipo abstrato, para que eles possam depender dele
// via DI (ADR 0008).
builder.Services.AddScoped<DbContext>(sp => sp.GetRequiredService<Fecha11DbContext>());

// Identity (módulo) + stores do EF Core sobre o `Fecha11DbContext`. Fica fora
// da cadeia fluente abaixo porque `AddIdentityModule()` retorna
// `IdentityBuilder` (não `IServiceCollection`) — ver `IdentityModuleExtensions`.
builder.Services.AddIdentityModule().AddEntityFrameworkStores<Fecha11DbContext>();

// Infraestrutura de autenticação (R7, spec 0002): sem nenhum esquema real
// ainda — a spec 0003 adiciona JWT. Por ora toda requisição continua
// anônima; isto só habilita `app.UseAuthentication()` no pipeline, exigido
// pelo gate de acesso (`Policies.EmailVerified`) para que `HttpContext.User`
// seja populado quando um esquema de autenticação existir.
builder.Services.AddAuthentication();

// Chaves de Data Protection persistidas no Postgres, não no filesystem
// efêmero do Render — sem isso, todo link de verificação pendente seria
// invalidado a cada reinício/hibernação (ADR 0008).
builder.Services.AddDataProtection()
    .PersistKeysToDbContext<Fecha11DbContext>()
    // Nome de aplicação fixo: sem isso, o Data Protection deriva o
    // "application discriminator" do content root do processo — diferente
    // entre deploys/ambientes que rodem de paths distintos invalidaria as
    // chaves persistidas mesmo com o storage compartilhado acima.
    .SetApplicationName("Fecha11");

// Hangfire (R4): storage Postgres, mesma connection string do
// `Fecha11DbContext`. Sem dashboard (não é requisito desta fatia; reduz
// superfície exposta).
builder.Services.AddHangfire(configuration => configuration
    .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(options => options.UseNpgsqlConnection(
        builder.Configuration.GetConnectionString("Fecha11Db"))));

// Servidor de polling desligado nos testes de integração
// (`Hangfire:StartServer=false`, sobrescrito só pela `WebApplicationFactory`
// dos testes) — senão ficaria fazendo polling no Postgres durante toda a
// suíte, inclusive os testes de health-check da spec 0001. Default `true`.
if (builder.Configuration.GetValue("Hangfire:StartServer", true))
{
    builder.Services.AddHangfireServer();
}

// Envio do e-mail de verificação (R4): fake só em Development; fora disso,
// Resend real — fail-closed se `RESEND_API_KEY` estiver ausente/vazia (nunca
// registrar silenciosamente um sender que não funciona).
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<FakeVerificationEmailSender>();
    builder.Services.AddSingleton<IVerificationEmailSender>(
        sp => sp.GetRequiredService<FakeVerificationEmailSender>());
}
else
{
    var resendApiKey = builder.Configuration["RESEND_API_KEY"];
    if (string.IsNullOrWhiteSpace(resendApiKey))
    {
        throw new InvalidOperationException(
            "RESEND_API_KEY ausente. Fora de Development, o host não pode subir sem um " +
            "remetente de e-mail de verificação funcional (fail-closed, ver .docs/INTEGRATIONS.md).");
    }

    builder.Services.AddHttpClient<IVerificationEmailSender, ResendVerificationEmailSender>(client =>
    {
        client.BaseAddress = new Uri("https://api.resend.com/");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", resendApiKey);
    });
}

// Rate limiting nativo (`Microsoft.AspNetCore.RateLimiting`, sem pacote
// novo): janela fixa, 5 requisições/minuto por IP, aplicada aos 3 endpoints
// sensíveis de autenticação (`register`, `confirm-email`,
// `resend-verification` — ver `[EnableRateLimiting]` em `AuthController`).
// `RemoteIpAddress == null` acontece no `TestServer` dos testes de
// integração — tratado com uma chave de fallback fixa, nunca lançando.
builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy(RateLimiterPolicyNames.AuthEndpoints, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    // Sem isto, `Microsoft.AspNetCore.RateLimiting` responde 503 (default)
    // quando o limite é excedido — status errado (bug do ciclo 1 de
    // correção). Problem Details via `IProblemDetailsService` (já registrado
    // por `AddProblemDetails()` acima), mesmo padrão dos demais endpoints
    // desta spec, com 429 (Too Many Requests).
    options.OnRejected = async (rejectedContext, cancellationToken) =>
    {
        rejectedContext.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;

        var problemDetailsService = rejectedContext.HttpContext.RequestServices
            .GetRequiredService<IProblemDetailsService>();

        await problemDetailsService.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = rejectedContext.HttpContext,
            ProblemDetails = new ProblemDetails
            {
                Type = "https://fecha11.app/errors/too-many-requests",
                Title = "Muitas requisições",
                Detail = "Limite de requisições excedido. Tente novamente em instantes.",
                Status = StatusCodes.Status429TooManyRequests,
            },
        });
    };
});

builder.Services
    .AddUsersModule()
    .AddMatchesModule()
    .AddReservationsModule()
    .AddDiscoveryModule()
    .AddNotificationsModule()
    .AddMediaModule()
    .AddAdministrationModule();

var app = builder.Build();

// Render fica atrás de proxy reverso — sem isso, o rate limiter e o log
// veriam o IP do proxy, não do cliente real. O Render não expõe um IP de
// proxy fixo conhecido para popular `KnownNetworks`/`KnownProxies` com
// antecedência (limitação aceita, ver `.docs/INFRASTRUCTURE.md`).
//
// Mitigação PARCIAL, não solução completa (bug de segurança do ciclo 1 de
// correção, reavaliado no ciclo de revisão do Advisor — não prometer mais do
// que o código garante): isto NÃO é uma lista de proxies confiáveis — é só um
// limite de quantos hops do cabeçalho são processados. Com
// `KnownNetworks`/`KnownProxies` vazios e sem `ForwardLimit`, o middleware
// confiava em qualquer `X-Forwarded-For` recebido, inclusive forjado por um
// cliente externo direto — bypass total do rate limit (12 requisições com
// IPs forjados diferentes passaram sem limite). `ForwardLimit = 1` processa
// só o hop mais à direita da cadeia recebida, descartando qualquer IP à
// esquerda que o cliente tenha forjado.
//
// Isso só protege de verdade se o Render for o ÚNICO hop que anexa
// `X-Forwarded-For` antes do Kestrel — ou seja, se não houver outro
// proxy/CDN na frente do Render adicionando mais um hop à cadeia. Um cliente
// que fale direto com o Kestrel (sem passar pelo Render) e mande um único IP
// forjado em `X-Forwarded-For` ainda escolhe livremente a própria partição do
// rate limit — `ForwardLimit = 1` não distingue "hop forjado pelo cliente"
// de "hop legítimo anexado pelo proxy". Esta premissa (um hop só, sempre
// anexado pelo Render) não foi validada contra o comportamento real do Render
// em produção; até essa validação, não tratar isto como proteção completa
// contra bypass do rate limit.
var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    ForwardLimit = 1,
};
forwardedHeadersOptions.KnownIPNetworks.Clear();
forwardedHeadersOptions.KnownProxies.Clear();
app.UseForwardedHeaders(forwardedHeadersOptions);

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();

if (app.Environment.IsDevelopment())
{
    app.UseCors(DevelopmentCorsPolicy);
}

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

// Endpoint de desenvolvimento (R4): expõe o último link capturado pelo
// `FakeVerificationEmailSender`. Minimal API mapeada só dentro deste `if` —
// nunca um controller, que ganharia `AddApplicationPart` e ficaria
// descoberto em qualquer ambiente, independente da checagem de ambiente.
if (app.Environment.IsDevelopment())
{
    app.Logger.LogWarning(
        "Endpoint de desenvolvimento mapeado: GET /api/v1/dev/last-email (só disponível em Development).");

    app.MapGet("/api/v1/dev/last-email", (string to, FakeVerificationEmailSender sender) =>
        sender.TryGetLastLink(to, out var confirmationLink)
            ? Results.Ok(new { to, confirmationLink })
            : Results.NotFound());
}

app.Run();

// Torna `Program` acessível ao `WebApplicationFactory<Program>` dos testes de
// integração (`Fecha11.Api.Tests`) — padrão para apps com top-level statements.
public partial class Program;
