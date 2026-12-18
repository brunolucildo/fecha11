using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Fecha11.Api.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Fecha11.Modules.Administration.Presentation;
using Fecha11.Modules.Discovery.Presentation;
using Fecha11.Modules.Identity.Infrastructure.Authentication;
using Fecha11.Modules.Identity.Infrastructure.EmailSending;
using Fecha11.Modules.Identity.Infrastructure;
using Fecha11.Modules.Identity.Presentation;
using Fecha11.Modules.Matches.Application;
using Fecha11.Modules.Matches.Presentation;
using Fecha11.Modules.Media.Presentation;
using Fecha11.Modules.Notifications.Application;
using Fecha11.Modules.Notifications.Infrastructure.EmailSending;
using Fecha11.Modules.Notifications.Presentation;
using Fecha11.Modules.Achievements.Presentation;
using Fecha11.Modules.Chat.Presentation;
using Fecha11.Modules.Groups.Presentation;
using Fecha11.Modules.Messages.Presentation;
using Fecha11.Modules.Subscriptions.Presentation;
using Fecha11.Modules.Reviews.Presentation;
using Fecha11.Modules.Reservations.Presentation;
using Fecha11.Modules.Users.Presentation;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

// `AddControllers()` só descobre controllers do assembly de entrada por
// padrão — sem `AddApplicationPart`, os controllers do módulo Identity (e de
// qualquer módulo futuro) não aparecem (404 silencioso). Módulo Users
// adicionado na spec 0005, fatia 1 (`MeController`, primeiro controller
// deste módulo).
builder.Services.AddControllers()
    .AddApplicationPart(typeof(IdentityModuleExtensions).Assembly)
    .AddApplicationPart(typeof(UsersModuleExtensions).Assembly)
    .AddApplicationPart(typeof(MatchesModuleExtensions).Assembly)
    .AddApplicationPart(typeof(ReservationsModuleExtensions).Assembly)
    .AddApplicationPart(typeof(NotificationsModuleExtensions).Assembly)
    .AddApplicationPart(typeof(ReviewsModuleExtensions).Assembly)
    .AddApplicationPart(typeof(AchievementsModuleExtensions).Assembly)
    .AddApplicationPart(typeof(GroupsModuleExtensions).Assembly)
    .AddApplicationPart(typeof(ChatModuleExtensions).Assembly)
    .AddApplicationPart(typeof(MessagesModuleExtensions).Assembly)
    .AddApplicationPart(typeof(SubscriptionsModuleExtensions).Assembly);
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
        policy.WithOrigins(
                builder.Configuration["FRONTEND_URL"]?.Trim().TrimEnd('/') is { Length: > 0 } frontendUrl && frontendUrl != "*"
                    ? frontendUrl
                    : "http://localhost:3000")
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

// Autenticação JWT (R1, R7, spec 0003 — ADR 0009). Chave de assinatura via
// `JWT_SIGNING_KEY` (variável simples, mesmo padrão do `RESEND_API_KEY`
// acima): fail-closed fora de Development quando ausente ou com menos de 256
// bits (medidos em bytes UTF-8, não em caracteres). Em Development, ausente
// vira uma chave fixa de desenvolvimento (não é segredo real — `.docs/RULES.md`
// §3), só para não exigir a variável localmente.
const string DevelopmentJwtSigningKey =
    "fecha11-dev-only-jwt-signing-key-not-a-secret-32-bytes-minimum";

var jwtSigningKey = builder.Configuration["JWT_SIGNING_KEY"];
if (string.IsNullOrWhiteSpace(jwtSigningKey))
{
    if (!builder.Environment.IsDevelopment())
    {
        throw new InvalidOperationException(
            "JWT_SIGNING_KEY ausente. Fora de Development, o host não pode subir sem uma chave de " +
            "assinatura de JWT válida (fail-closed, ver .adrs/0009-esquema-de-sessao-jwt.md).");
    }

    jwtSigningKey = DevelopmentJwtSigningKey;
}
else if (!builder.Environment.IsDevelopment() && Encoding.UTF8.GetByteCount(jwtSigningKey) < 32)
{
    throw new InvalidOperationException(
        "JWT_SIGNING_KEY precisa ter pelo menos 256 bits (32 bytes UTF-8) fora de Development " +
        "(fail-closed, ver .adrs/0009-esquema-de-sessao-jwt.md).");
}

builder.Services.Configure<JwtOptions>(options => options.SigningKey = jwtSigningKey);

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = JwtTokenGenerator.Issuer,
            ValidateAudience = true,
            ValidAudience = JwtTokenGenerator.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSigningKey)),
            ValidateLifetime = true,
            // Default de 5 min tornaria "access token expirado" um teste
            // lento e R4 (renovação) difícil de provar de verdade (plano).
            ClockSkew = TimeSpan.Zero,
        };

        // R7/ADR 0009: sem isto, uma chamada autenticada sem token válido
        // devolveria um 401 de corpo vazio, não o Problem Details que R7
        // exige. Complementa, sem alterar,
        // `ProblemDetailsAuthorizationMiddlewareResultHandler` (spec 0002),
        // que trata só o caso Forbidden/403 da policy EmailVerified — esta é
        // a falha de autenticação (401), um caso diferente.
        options.Events = new JwtBearerEvents
        {
            OnChallenge = async context =>
            {
                // O handler default só escreve WWW-Authenticate depois de
                // `Events.Challenge` rodar, e só se o evento não tiver
                // marcado a resposta como tratada — `HandleResponse()` abaixo
                // o impediria de rodar. Escrito aqui manualmente (mesmo valor
                // que o handler default usaria, `options.Challenge`) para
                // preservar o cabeçalho, não removê-lo.
                if (!context.Response.Headers.ContainsKey(HeaderNames.WWWAuthenticate))
                {
                    context.Response.Headers.Append(HeaderNames.WWWAuthenticate, context.Options.Challenge);
                }

                context.HandleResponse();

                context.Response.StatusCode = StatusCodes.Status401Unauthorized;

                var problemDetailsService = context.HttpContext.RequestServices
                    .GetRequiredService<IProblemDetailsService>();

                await problemDetailsService.WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = context.HttpContext,
                    ProblemDetails = new ProblemDetails
                    {
                        Type = "https://fecha11.app/errors/unauthenticated",
                        Title = "Não autenticado",
                        Detail = "Token de acesso ausente, inválido ou expirado.",
                        Status = StatusCodes.Status401Unauthorized,
                    },
                });
            },
        };
    });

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

// Envio do e-mail de redefinição de senha (R1 — spec 0004): mesmo padrão
// exato do bloco acima (fake só em Development, Resend real fora disso,
// fail-closed se `RESEND_API_KEY` ausente/vazia) — mesma chave do Resend,
// classe própria (`IPasswordResetEmailSender`), não uma generalização.
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<FakePasswordResetEmailSender>();
    builder.Services.AddSingleton<IPasswordResetEmailSender>(
        sp => sp.GetRequiredService<FakePasswordResetEmailSender>());
}
else
{
    var resendApiKeyForPasswordReset = builder.Configuration["RESEND_API_KEY"];
    if (string.IsNullOrWhiteSpace(resendApiKeyForPasswordReset))
    {
        throw new InvalidOperationException(
            "RESEND_API_KEY ausente. Fora de Development, o host não pode subir sem um " +
            "remetente de e-mail de redefinição de senha funcional (fail-closed, ver .docs/INTEGRATIONS.md).");
    }

    builder.Services.AddHttpClient<IPasswordResetEmailSender, ResendPasswordResetEmailSender>(client =>
    {
        client.BaseAddress = new Uri("https://api.resend.com/");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", resendApiKeyForPasswordReset);
    });
}

// Geocodificação de endereço de partida (R11 — spec 0006): fake só em
// Development; fora disso, Google Maps real — fail-closed se
// GOOGLE_MAPS_API_KEY estiver ausente/vazia (nunca registrar um
// geocodificador que não funciona). Mesmo padrão exato dos blocos do Resend
// acima, posicionado depois deles.
//
// Opt-in em Development: `Geocoding:Provider=Google` (valor padrão `Fake`)
// usa o geocodificador real do Google — o fake devolve sempre a mesma
// coordenada, então todas as partidas locais ficariam à mesma distância.
// Exige `GOOGLE_MAPS_API_KEY` (fail-closed, como fora de Development), gasta
// cota da Geocoding API e só afeta o geocodificador: a foto do local
// continua fake em Development. Fora de Development o valor é ignorado
// (sempre Google). Os testes de integração rodam em Development sem essa
// chave de configuração, então seguem no fake.
var useGoogleGeocoder = !builder.Environment.IsDevelopment();
if (builder.Environment.IsDevelopment()
    && builder.Configuration["Geocoding:Provider"]?.Trim() is { Length: > 0 } developmentGeocodingProvider)
{
    if (string.Equals(developmentGeocodingProvider, "Google", StringComparison.OrdinalIgnoreCase))
    {
        useGoogleGeocoder = true;
    }
    else if (!string.Equals(developmentGeocodingProvider, "Fake", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException(
            $"Geocoding:Provider inválido ('{developmentGeocodingProvider}'). Valores aceitos em Development: " +
            "'Fake' (padrão) ou 'Google' (exige GOOGLE_MAPS_API_KEY).");
    }
}

// Opt-in em Development para a foto do local (spec 0015):
// `PlaceImages:Provider=Google` (padrão `Fake`) usa a Places API (New) real,
// que gasta cota (até 3 chamadas por "Usar imagem do local"). É independente
// de `Geocoding:Provider` e exige `GOOGLE_MAPS_API_KEY` (fail-closed). Fora
// de Development o valor é ignorado (sempre Google).
var useGooglePlaceImage = !builder.Environment.IsDevelopment();
if (builder.Environment.IsDevelopment()
    && builder.Configuration["PlaceImages:Provider"]?.Trim() is { Length: > 0 } developmentPlaceImageProvider)
{
    if (string.Equals(developmentPlaceImageProvider, "Google", StringComparison.OrdinalIgnoreCase))
    {
        useGooglePlaceImage = true;
    }
    else if (!string.Equals(developmentPlaceImageProvider, "Fake", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException(
            $"PlaceImages:Provider inválido ('{developmentPlaceImageProvider}'). Valores aceitos em Development: " +
            "'Fake' (padrão) ou 'Google' (exige GOOGLE_MAPS_API_KEY).");
    }
}

if (useGoogleGeocoder || useGooglePlaceImage)
{
    var googleMapsApiKey = builder.Configuration["GOOGLE_MAPS_API_KEY"];
    if (string.IsNullOrWhiteSpace(googleMapsApiKey))
    {
        throw new InvalidOperationException(
            "GOOGLE_MAPS_API_KEY ausente. Fora de Development (ou com Geocoding:Provider=Google ou " +
            "PlaceImages:Provider=Google), o host não pode subir sem uma chave do Google Maps funcional " +
            "(fail-closed, ver .docs/INTEGRATIONS.md).");
    }

    builder.Services.AddSingleton(
        new Fecha11.Modules.Matches.Infrastructure.GoogleMapsGeocodingOptions(googleMapsApiKey));
}

if (!useGoogleGeocoder)
{
    builder.Services.AddSingleton<Fecha11.Modules.Matches.Infrastructure.FakeAddressGeocoder>();
    builder.Services.AddSingleton<IAddressGeocoder>(
        sp => sp.GetRequiredService<Fecha11.Modules.Matches.Infrastructure.FakeAddressGeocoder>());
}
else
{
    // Registrado contra a interface, não a classe concreta (mesmo motivo do
    // Resend acima): sem isso, CreateMatchUseCase, que pede IAddressGeocoder
    // via DI, não conseguiria resolver a dependência.
    builder.Services.AddHttpClient<IAddressGeocoder, Fecha11.Modules.Matches.Infrastructure.GoogleMapsAddressGeocoder>(client =>
    {
        client.BaseAddress = new Uri("https://maps.googleapis.com/");
        client.Timeout = TimeSpan.FromSeconds(5);
    });

}

// Foto do local (spec 0015): fake em Development (mesmo com
// `Geocoding:Provider=Google`, para não gastar cota da Places API) a não ser
// que `PlaceImages:Provider=Google`; fora disso, Places API (New) com a mesma
// chave (já validada acima); sem seguir redirects.
if (!useGooglePlaceImage)
{
    builder.Services.AddSingleton<Fecha11.Modules.Matches.Application.IPlaceImageProvider, Fecha11.Modules.Matches.Infrastructure.FakePlaceImageProvider>();
}
else
{
    // Teto mensal de chamadas à Places API, sempre abaixo da menor franquia
    // gratuita (1.000 por SKU): `PlaceImages:MonthlyCallLimit` (padrão 900,
    // máximo 999, 0 desliga a foto do Google). Contado no Postgres, por tipo
    // de chamada, antes de cada chamada sair.
    var placesMonthlyLimit = builder.Configuration.GetValue(
        "PlaceImages:MonthlyCallLimit",
        Fecha11.Modules.Matches.Application.PlacesCallBudgetOptions.Default);
    if (placesMonthlyLimit < 0 || placesMonthlyLimit > Fecha11.Modules.Matches.Application.PlacesCallBudgetOptions.MaxAllowed)
    {
        throw new InvalidOperationException(
            $"PlaceImages:MonthlyCallLimit inválido ({placesMonthlyLimit}). Use um valor entre 0 e " +
            $"{Fecha11.Modules.Matches.Application.PlacesCallBudgetOptions.MaxAllowed} (a franquia gratuita mensal é 1.000 por SKU).");
    }

    builder.Services.AddSingleton(new Fecha11.Modules.Matches.Application.PlacesCallBudgetOptions(placesMonthlyLimit));
    builder.Services.AddScoped<Fecha11.Modules.Matches.Application.IPlacesCallBudget, Fecha11.Modules.Matches.Infrastructure.PlacesCallBudget>();
    builder.Services.AddHttpClient<Fecha11.Modules.Matches.Application.IPlaceImageProvider, Fecha11.Modules.Matches.Infrastructure.GooglePlacesImageProvider>(client =>
    {
        client.BaseAddress = new Uri("https://places.googleapis.com/");
        client.Timeout = TimeSpan.FromSeconds(5);
    })
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
}

// E-mail de notificações (spec 0019): fake só em Development; fora disso,
// Resend real com a mesma chave já validada acima (`RESEND_API_KEY`, sem
// credencial nova). `FRONTEND_URL` monta os links dos e-mails: fora de
// Development é obrigatória, absoluta, https, sem barra final, query nem fragmento (fail-closed,
// depois dos demais blocos fail-closed); em Development o padrão é o front local.
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<FakeNotificationEmailSender>();
    builder.Services.AddSingleton<INotificationEmailSender>(
        sp => sp.GetRequiredService<FakeNotificationEmailSender>());

    builder.Services.AddSingleton(new NotificationEmailOptions(
        builder.Configuration["FRONTEND_URL"]?.Trim().TrimEnd('/') is { Length: > 0 } developmentFrontendUrl
            ? developmentFrontendUrl
            : "http://localhost:3000"));
}
else
{
    var frontendUrl = builder.Configuration["FRONTEND_URL"]?.Trim();
    if (string.IsNullOrWhiteSpace(frontendUrl)
        || !Uri.TryCreate(frontendUrl, UriKind.Absolute, out var frontendUri)
        || frontendUri.Scheme != Uri.UriSchemeHttps
        || frontendUrl.EndsWith('/')
        || frontendUri.Query.Length > 0
        || frontendUri.Fragment.Length > 0
        || frontendUrl.Contains('?')
        || frontendUrl.Contains('#'))
    {
        throw new InvalidOperationException(
            "FRONTEND_URL ausente ou inválida. Fora de Development, o host não pode subir sem uma URL " +
            "absoluta https, sem barra final, query nem fragmento, para os links dos e-mails (fail-closed, ver .docs/INFRASTRUCTURE.md).");
    }

    builder.Services.AddSingleton(new NotificationEmailOptions(frontendUrl));

    var resendApiKeyForNotifications = builder.Configuration["RESEND_API_KEY"]!;
    builder.Services.AddHttpClient<INotificationEmailSender, ResendNotificationEmailSender>(client =>
    {
        client.BaseAddress = new Uri("https://api.resend.com/");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", resendApiKeyForNotifications);
        client.Timeout = TimeSpan.FromSeconds(10);
    });
}

// Armazenamento de imagens da capa da partida (spec 0015, ADR 0023): fake em
// memória só em Development; fora disso, Supabase Storage real — fail-closed se
// SUPABASE_URL, SUPABASE_STORAGE_KEY ou SUPABASE_STORAGE_BUCKET estiverem
// ausentes/inválidas (mesmo padrão dos blocos do Resend e do Google acima,
// depois dos demais fail-closed). O host também decide a base pública das URLs
// de capa (`CoverImageUrlOptions`), que o módulo Matches usa para montar o
// `coverImageUrl`.
if (builder.Environment.IsDevelopment())
{
    var fakeImageStorage = new Fecha11.Modules.Media.Infrastructure.FakeImageStorage();
    builder.Services.AddSingleton(fakeImageStorage);
    builder.Services.AddSingleton<Fecha11.Shared.Contracts.Media.IImageStorage>(fakeImageStorage);
    builder.Services.AddSingleton(new CoverImageUrlOptions(
        builder.Configuration["Media:DevPublicBaseUrl"]?.Trim().TrimEnd('/') is { Length: > 0 } devImagesBase
            ? devImagesBase
            : "http://localhost:5047/api/v1/dev/images"));
    builder.Services.AddSingleton(new Fecha11.Modules.Users.Application.UserPhotoUrlOptions(
        builder.Configuration["Media:DevPublicBaseUrl"]?.Trim().TrimEnd('/') is { Length: > 0 } devPhotosBase
            ? devPhotosBase
            : "http://localhost:5047/api/v1/dev/images"));
}
else
{
    var supabaseUrl = builder.Configuration["SUPABASE_URL"]?.Trim();
    var supabaseKey = builder.Configuration["SUPABASE_STORAGE_KEY"]?.Trim();
    var supabaseBucket = builder.Configuration["SUPABASE_STORAGE_BUCKET"]?.Trim();
    if (string.IsNullOrWhiteSpace(supabaseUrl)
        || !Uri.TryCreate(supabaseUrl, UriKind.Absolute, out var supabaseUri)
        || supabaseUri.Scheme != Uri.UriSchemeHttps
        || supabaseUrl.Contains('?')
        || supabaseUrl.Contains('#')
        || string.IsNullOrWhiteSpace(supabaseKey)
        || string.IsNullOrWhiteSpace(supabaseBucket)
        || supabaseBucket.Contains('/'))
    {
        throw new InvalidOperationException(
            "SUPABASE_URL (https absoluta, sem query nem fragmento), SUPABASE_STORAGE_KEY e SUPABASE_STORAGE_BUCKET " +
            "ausentes ou inválidas. Fora de Development, o host não pode subir sem o Supabase Storage configurado " +
            "(fail-closed, ver .docs/INFRASTRUCTURE.md).");
    }

    var supabaseOptions = new Fecha11.Modules.Media.Infrastructure.SupabaseStorageOptions(
        supabaseUrl.TrimEnd('/'), supabaseKey, supabaseBucket);
    builder.Services.AddSingleton(supabaseOptions);
    builder.Services.AddSingleton(new CoverImageUrlOptions(supabaseOptions.PublicBaseUrl));
    builder.Services.AddSingleton(new Fecha11.Modules.Users.Application.UserPhotoUrlOptions(supabaseOptions.PublicBaseUrl));
    builder.Services.AddSupabaseImageStorageClient();
}

// Web Push (spec 0020, ADR 0024): fora de Development, `VAPID_PUBLIC_KEY`,
// `VAPID_PRIVATE_KEY` e `VAPID_SUBJECT` válidos são obrigatórios (fail-closed, mesmo
// padrão do Supabase). Em Development há um par fixo de DEV em
// `appsettings.Development.json` (`Push:DevVapid*`), nunca usado fora dele.
if (builder.Environment.IsDevelopment())
{
    var devPush = new Dictionary<string, string?>
    {
        ["VAPID_PUBLIC_KEY"] = builder.Configuration["VAPID_PUBLIC_KEY"] ?? builder.Configuration["Push:DevVapidPublicKey"],
        ["VAPID_PRIVATE_KEY"] = builder.Configuration["VAPID_PRIVATE_KEY"] ?? builder.Configuration["Push:DevVapidPrivateKey"],
        ["VAPID_SUBJECT"] = builder.Configuration["VAPID_SUBJECT"] ?? "mailto:dev@fecha11.local",
    };
    builder.Services.AddSingleton(Fecha11.Modules.Notifications.Infrastructure.PushSending.PushOptions.FromConfiguration(
        new ConfigurationBuilder().AddConfiguration(builder.Configuration).AddInMemoryCollection(devPush).Build()));
}
else
{
    builder.Services.AddSingleton(
        Fecha11.Modules.Notifications.Infrastructure.PushSending.PushOptions.FromConfiguration(builder.Configuration));
}

// Envio de Web Push (spec 0020): fake em memória só em Development; fora dele,
// Lib.Net.Http.WebPush com cliente HTTP sem redirecionamento e timeout de 10 s.
if (builder.Environment.IsDevelopment())
{
    builder.Services.AddSingleton<Fecha11.Modules.Notifications.Infrastructure.PushSending.FakeWebPushSender>();
    builder.Services.AddSingleton<Fecha11.Modules.Notifications.Infrastructure.PushSending.IWebPushSender>(
        sp => sp.GetRequiredService<Fecha11.Modules.Notifications.Infrastructure.PushSending.FakeWebPushSender>());
}
else
{
    builder.Services.AddHttpClient(Fecha11.Modules.Notifications.Infrastructure.PushSending.LibWebPushSender.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
    builder.Services.AddSingleton<
        Fecha11.Modules.Notifications.Infrastructure.PushSending.IWebPushSender,
        Fecha11.Modules.Notifications.Infrastructure.PushSending.LibWebPushSender>();
}

builder.Services.AddSingleton<
    Fecha11.Shared.Contracts.Media.IImageSanitizer,
    Fecha11.Modules.Media.Application.ImageSanitizer>();

// Rate limiting nativo (`Microsoft.AspNetCore.RateLimiting`, sem pacote
// novo): janela fixa por IP, com dois orçamentos separados (spec 0003, ADR
// 0009) — `AuthEndpoints` (mais restrito, força bruta: `register`,
// `confirm-email`, `resend-verification`, `login`) e `SessionMaintenance`
// (mais generoso: `me`, `refresh` e `logout`, chamados toda vez que o usuário
// legítimo recarrega a página ou navega — ver `[EnableRateLimiting]` em
// `AuthController`).
// `PermitLimit` configurável por `appsettings` (não mais uma constante) para
// que `appsettings.Development.json` possa afrouxar os dois sem exigir
// redeploy de código — produção continua nos defaults restritivos abaixo.
// `RemoteIpAddress == null` acontece no `TestServer` dos testes de
// integração — tratado com uma chave de fallback fixa, nunca lançando.
var authEndpointsPermitLimit = builder.Configuration.GetValue("RateLimiting:AuthEndpoints:PermitLimit", 5);
var sessionMaintenancePermitLimit = builder.Configuration.GetValue("RateLimiting:SessionMaintenance:PermitLimit", 30);
// R11/plano "Integrações" (spec 0006): POST/PATCH /api/v1/matches chamam a
// Geocoding API (paga/com cota) a cada requisição bem-sucedida de validação —
// orçamento próprio do módulo Matches, não compartilhado com AuthEndpoints.
var matchMutationsPermitLimit = builder.Configuration.GetValue("RateLimiting:MatchMutations:PermitLimit", 20);
// R2/plano "Busca manual e geocodificação" (spec 0008, fatia 1b):
// POST /api/v1/matches/search-location também chama a Geocoding API (paga/com
// cota) — orçamento próprio, não compartilhado com MatchMutations.
var locationSearchPermitLimit = builder.Configuration.GetValue("RateLimiting:LocationSearch:PermitLimit", 10);
// R7 (spec 0009, fatia 1b): GET /api/v1/matches/{id}/preview é anônimo e
// chamado pelo servidor do Next (um IP só) — limite generoso, só contra abuso
// direto.
var matchPreviewPermitLimit = builder.Configuration.GetValue("RateLimiting:MatchPreview:PermitLimit", 300);
// Spec 0038: GET /api/v1/matches/share/{code} é anônimo e também chamado pelo servidor do Next.
var publicSharePermitLimit = builder.Configuration.GetValue("RateLimiting:PublicShare:PermitLimit", 300);
// Spec 0038 (R18): gerar novo link da partida — orçamento próprio por usuário.
var shareCodeRegenerationPermitLimit = builder.Configuration.GetValue("RateLimiting:ShareCodeRegeneration:PermitLimit", 10);
// Spec 0015: upload/remoção de capa (processa imagem e escreve no storage) —
// orçamento próprio por usuário.
var imageUploadsPermitLimit = builder.Configuration.GetValue("RateLimiting:ImageUploads:PermitLimit", 10);
// Spec 0034: envio/remoção da foto de perfil — orçamento próprio por usuário.
var profilePhotoUploadsPermitLimit = builder.Configuration.GetValue("RateLimiting:ProfilePhotoUploads:PermitLimit", 10);
var pushSubscriptionsPermitLimit = builder.Configuration.GetValue("RateLimiting:PushSubscriptions:PermitLimit", 20);
var playerStatisticsPermitLimit = builder.Configuration.GetValue("RateLimiting:PlayerStatistics:PermitLimit", 30);
var badgesPermitLimit = builder.Configuration.GetValue("RateLimiting:Badges:PermitLimit", 30);
var groupMatchInvitesPermitLimit = builder.Configuration.GetValue("RateLimiting:GroupMatchInvites:PermitLimit", 5);
var chatMessagesPermitLimit = builder.Configuration.GetValue("RateLimiting:ChatMessages:PermitLimit", 20);
var chatReadsPermitLimit = builder.Configuration.GetValue("RateLimiting:ChatReads:PermitLimit", 60);
var dmMessagesPermitLimit = builder.Configuration.GetValue("RateLimiting:DmMessages:PermitLimit", 20);
var dmReadsPermitLimit = builder.Configuration.GetValue("RateLimiting:DmReads:PermitLimit", 60);
var dmActionsPermitLimit = builder.Configuration.GetValue("RateLimiting:DmActions:PermitLimit", 10);
var subscriptionActionsPermitLimit = builder.Configuration.GetValue("RateLimiting:SubscriptionActions:PermitLimit", 10);
var billingWebhookPermitLimit = builder.Configuration.GetValue("RateLimiting:BillingWebhook:PermitLimit", 120);
var groupInvitesPermitLimit = builder.Configuration.GetValue("RateLimiting:GroupInvites:PermitLimit", 5);
var reviewMutationsPermitLimit = builder.Configuration.GetValue("RateLimiting:ReviewMutations:PermitLimit", 10);
var placeLookupsPermitLimit = builder.Configuration.GetValue("RateLimiting:PlaceLookups:PermitLimit", 10);
var placeImagePermitLimit = builder.Configuration.GetValue("RateLimiting:PlaceImage:PermitLimit", 60);
// Spec 0031 (R5): listagem pública de partidas, só anônimos contam (por IP).
var publicMatchListPermitLimit = builder.Configuration.GetValue("RateLimiting:PublicMatchList:PermitLimit", 60);

builder.Services.AddRateLimiter(options =>
{
    options.AddPolicy(RateLimiterPolicyNames.AuthEndpoints, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = authEndpointsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(RateLimiterPolicyNames.SessionMaintenance, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = sessionMaintenancePermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    // Policy própria do módulo Matches (não a de Identity, mesmo nome de
    // classe por convenção, ADR 0003/0007) — nome plenamente qualificado de
    // propósito: um `using Fecha11.Modules.Matches.Infrastructure;` no topo
    // do arquivo colidiria com o `using Fecha11.Modules.Identity.Infrastructure;`
    // já existente (ambos têm um tipo `RateLimiterPolicyNames`), tornando
    // `RateLimiterPolicyNames.AuthEndpoints`/`SessionMaintenance` acima
    // ambíguos.
    options.AddPolicy(Fecha11.Modules.Matches.Infrastructure.RateLimiterPolicyNames.MatchMutations, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = matchMutationsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    // Diferente de MatchMutations (só IP): particiona por usuário autenticado
    // primeiro (claim NameIdentifier), IP só como fallback — evita que uma
    // operadora de celular com CGNAT (muitos usuários no mesmo IP) penalize
    // todo mundo junto (plano 0008, "Busca manual e geocodificação").
    options.AddPolicy(Fecha11.Modules.Matches.Infrastructure.RateLimiterPolicyNames.LocationSearch, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = locationSearchPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    // Por usuário autenticado, IP só como fallback (spec 0015), como LocationSearch.
    options.AddPolicy(Fecha11.Modules.Matches.Infrastructure.RateLimiterPolicyNames.ImageUploads, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = imageUploadsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    // Por usuário autenticado, IP só como fallback (spec 0038, R18), como ImageUploads.
    options.AddPolicy(Fecha11.Modules.Matches.Infrastructure.RateLimiterPolicyNames.ShareCodeRegeneration, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = shareCodeRegenerationPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    // Por usuário autenticado, IP só como fallback (spec 0034), como ImageUploads.
    options.AddPolicy(Fecha11.Modules.Users.Infrastructure.RateLimiterPolicyNames.ProfilePhotoUploads, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = profilePhotoUploadsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Notifications.Infrastructure.RateLimiterPolicyNames.PushSubscriptions, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = pushSubscriptionsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Reservations.Infrastructure.RateLimiterPolicyNames.PlayerStatistics, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = playerStatisticsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Achievements.Infrastructure.RateLimiterPolicyNames.Badges, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = badgesPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Messages.Infrastructure.RateLimiterPolicyNames.DmMessages, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = dmMessagesPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Messages.Infrastructure.RateLimiterPolicyNames.DmReads, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = dmReadsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Messages.Infrastructure.RateLimiterPolicyNames.DmActions, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = dmActionsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Subscriptions.Infrastructure.RateLimiterPolicyNames.SubscriptionActions, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = subscriptionActionsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    // Webhook do gateway: anônimo, então por IP.
    options.AddPolicy(Fecha11.Modules.Subscriptions.Infrastructure.RateLimiterPolicyNames.BillingWebhook, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = billingWebhookPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Chat.Infrastructure.RateLimiterPolicyNames.ChatMessages, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = chatMessagesPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Chat.Infrastructure.RateLimiterPolicyNames.ChatReads, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = chatReadsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Groups.Infrastructure.RateLimiterPolicyNames.GroupInvites, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = groupInvitesPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Reservations.Infrastructure.RateLimiterPolicyNames.GroupMatchInvites, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = groupMatchInvitesPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Reviews.Infrastructure.RateLimiterPolicyNames.ReviewMutations, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = reviewMutationsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Matches.Infrastructure.RateLimiterPolicyNames.PlaceLookups, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = placeLookupsPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    options.AddPolicy(Fecha11.Modules.Matches.Infrastructure.RateLimiterPolicyNames.PlaceImage, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)
                ?? httpContext.Connection.RemoteIpAddress?.ToString()
                ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = placeImagePermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    // Anônimo (R7, spec 0009): sem usuário autenticado, só IP.
    options.AddPolicy(Fecha11.Modules.Matches.Infrastructure.RateLimiterPolicyNames.MatchPreview, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = matchPreviewPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    // Spec 0038: link curto anônimo, só IP.
    options.AddPolicy(Fecha11.Modules.Matches.Infrastructure.RateLimiterPolicyNames.PublicShare, httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = publicSharePermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));

    // Spec 0031 (R5): autenticado (identidade já validada pelo JWT) não tem
    // limite; qualquer outro caso — inclusive token inválido — é anônimo e
    // consome a cota do IP. Nunca decide pela presença do cabeçalho.
    options.AddPolicy(Fecha11.Modules.Matches.Infrastructure.RateLimiterPolicyNames.PublicMatchList, httpContext =>
        httpContext.User.Identity?.IsAuthenticated == true
            ? RateLimitPartition.GetNoLimiter("authenticated")
            : RateLimitPartition.GetFixedWindowLimiter(
                httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = publicMatchListPermitLimit,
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

// Cobrança da assinatura do organizador (spec 0029, ADR 0033). `Billing:Provider`: `None` (padrão — sem
// assinatura, sem limite e sem destaque; é o estado de produção até existir um meio real de pagar), `Fake`
// (gateway em memória, só em Development) ou, no futuro, `Stripe` (adaptador ainda não implementado). Qualquer
// outro valor, `Fake` fora de Development, `Stripe` agora ou provedor ligado sem `Billing:WebhookSecret`
// derrubam a inicialização (mesmo padrão fail-closed dos blocos do Resend e do Google acima).
var billingOptions = new Fecha11.Modules.Subscriptions.Application.BillingOptions
{
    Provider = builder.Configuration["Billing:Provider"]?.Trim() is { Length: > 0 } billingProvider
        ? billingProvider
        : Fecha11.Modules.Subscriptions.Application.BillingOptions.None,
    WebhookSecret = builder.Configuration["Billing:WebhookSecret"]?.Trim() ?? string.Empty,
    PlanPriceLabel = builder.Configuration["Billing:PlanPriceLabel"]?.Trim() ?? string.Empty,
    GraceDays = Math.Max(0, builder.Configuration.GetValue("Billing:GraceDays", 3)),
    FreeActiveMatchLimit = Math.Max(1, builder.Configuration.GetValue("Billing:FreeActiveMatchLimit", 3)),
};
builder.Services.AddSingleton(billingOptions);
builder.Services.AddSingleton(TimeProvider.System);
if (!billingOptions.Enabled)
{
    builder.Services.AddSingleton<Fecha11.Modules.Subscriptions.Application.IBillingGateway,
        Fecha11.Modules.Subscriptions.Application.NullBillingGateway>();
}
else if (string.Equals(billingOptions.Provider, Fecha11.Modules.Subscriptions.Application.BillingOptions.Fake, StringComparison.OrdinalIgnoreCase)
    && builder.Environment.IsDevelopment())
{
    if (string.IsNullOrEmpty(billingOptions.WebhookSecret))
    {
        throw new InvalidOperationException("Billing:WebhookSecret é obrigatório com a cobrança ligada.");
    }

    builder.Services.AddSingleton<Fecha11.Modules.Subscriptions.Application.FakeBillingGateway>();
    builder.Services.AddSingleton<Fecha11.Modules.Subscriptions.Application.IBillingGateway>(
        sp => sp.GetRequiredService<Fecha11.Modules.Subscriptions.Application.FakeBillingGateway>());
}
else
{
    throw new InvalidOperationException(
        $"Billing:Provider '{billingOptions.Provider}' inválido ou indisponível neste ambiente (use None; Fake só em Development; Stripe ainda não implementado).");
}

builder.Services
    .AddUsersModule()
    .AddMatchesModule()
    .AddReservationsModule()
    .AddDiscoveryModule()
    .AddNotificationsModule()
    .AddReviewsModule()
    .AddAchievementsModule()
    .AddGroupsModule()
    .AddChatModule()
    .AddMessagesModule()
    .AddSubscriptionsModule()
    .AddMediaModule()
    .AddAdministrationModule();

var app = builder.Build();

// Lembrete de partida (spec 0018, R7): recorrente a cada 10 min, só onde o
// servidor Hangfire roda (os testes usam StartServer=false e não tocam o storage).
if (app.Configuration.GetValue("Hangfire:StartServer", true))
{
    try
    {
        app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<SendMatchRemindersJob>(
            "match-reminders",
            job => job.ExecuteAsync(CancellationToken.None),
            "*/10 * * * *");
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Falha ao registrar o job recorrente match-reminders na subida.");
    }

    // Reconciliação das assinaturas de organizador (spec 0029): de hora em hora, só com a cobrança ligada.
    if (app.Services.GetRequiredService<Fecha11.Modules.Subscriptions.Application.BillingOptions>().Enabled)
    {
        try
        {
            app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<Fecha11.Modules.Subscriptions.Application.ReconcileSubscriptionsJob>(
                "reconcile-subscriptions",
                job => job.ExecuteAsync(CancellationToken.None),
                "7 * * * *");
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "Falha ao registrar o job recorrente reconcile-subscriptions na subida.");
        }
    }

    // E-mail das notificações (spec 0019): recorrente a cada minuto sobre o outbox.
    try
    {
        app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<SendNotificationEmailsJob>(
            "notification-emails",
            job => job.ExecuteAsync(CancellationToken.None),
            Cron.Minutely());
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Falha ao registrar o job recorrente notification-emails na subida.");
    }

    // Web Push das notificações (spec 0020): recorrente a cada minuto sobre o outbox.
    try
    {
        app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<SendNotificationPushesJob>(
            "notification-pushes",
            job => job.ExecuteAsync(CancellationToken.None),
            Cron.Minutely());
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Falha ao registrar o job recorrente notification-pushes na subida.");
    }
}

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
// IPs forjados diferentes passaram sem limite). `ForwardLimit` processa só os
// hops mais à direita da cadeia recebida, descartando qualquer IP à esquerda
// que o cliente tenha forjado.
//
// Com o rewrite do Next.js para `/api/v1/auth/*` (spec 0003, ADR 0009), o
// Render passa a ver mais um hop na frente (o próprio Vercel), além de si
// mesmo — por isso o default subiu de `1` para `2`. `ForwardedHeaders:ForwardLimit`
// é configurável (não uma constante) porque o número exato só pode ser
// confirmado contra o comportamento real do Render/Vercel em produção, ainda
// não provisionados — mesma categoria de risco já aceita pelo projeto (ver
// plano da spec 0003, "Riscos e rollback").
//
// Isso só protege de verdade se os hops conhecidos (Vercel + Render) forem os
// ÚNICOS que anexam `X-Forwarded-For` antes do Kestrel — ou seja, se não
// houver outro proxy/CDN adicionando mais um hop à cadeia. Um cliente que
// fale direto com o Kestrel (sem passar pelo Render) e mande um único IP
// forjado em `X-Forwarded-For` ainda escolhe livremente a própria partição do
// rate limit — `ForwardLimit` não distingue "hop forjado pelo cliente" de
// "hop legítimo anexado pelo proxy". Esta premissa (hops sempre anexados por
// Vercel/Render, nunca mais que isso) não foi validada contra o comportamento
// real deles em produção; até essa validação, não tratar isto como proteção
// completa contra bypass do rate limit.
var forwardedHeadersForwardLimit = builder.Configuration.GetValue("ForwardedHeaders:ForwardLimit", 2);
var forwardedHeadersOptions = new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
    ForwardLimit = forwardedHeadersForwardLimit,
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

app.UseAuthentication();
app.UseAuthorization();

// `UseRateLimiter()` depois de `UseAuthentication()`/`UseAuthorization()` —
// necessário para a policy `LocationSearch` (módulo Matches, spec 0008, fatia
// 1b), cuja função de partição lê `httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)`:
// antes da correção, a ordem (rate limiter primeiro) fazia `httpContext.User`
// ainda ser o ClaimsPrincipal anônimo padrão (autenticação não tinha rodado
// ainda), então a claim nunca era encontrada e o particionamento caía sempre
// no fallback de IP, silenciosamente — mesmo comportamento de `MatchMutations`
// (só IP), contradizendo o propósito da policy (achado do Advisor). As demais
// policies (`AuthEndpoints`/`SessionMaintenance`/`MatchMutations`) particionam
// só por IP — a ordem não as afeta.
app.UseRateLimiter();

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

    // Endpoint de desenvolvimento (R1 — spec 0004): expõe o último link
    // capturado pelo `FakePasswordResetEmailSender`, mesmo padrão exato de
    // `GET /api/v1/dev/last-email` acima.
    app.Logger.LogWarning(
        "Endpoint de desenvolvimento mapeado: GET /api/v1/dev/last-password-reset-email (só disponível em Development).");

    app.MapGet("/api/v1/dev/last-password-reset-email", (string to, FakePasswordResetEmailSender sender) =>
        sender.TryGetLastLink(to, out var resetLink)
            ? Results.Ok(new { to, resetLink })
            : Results.NotFound());

    // Endpoint de desenvolvimento (spec 0029): conclui o checkout simulado do usuário autenticado. Gera um webhook
    // assinado e o entrega ao MESMO handler do webhook real (nada de escrita direta de estado). Só existe com
    // `Billing:Provider=Fake`.
    if (app.Services.GetService<Fecha11.Modules.Subscriptions.Application.FakeBillingGateway>() is not null)
    {
        app.Logger.LogWarning(
            "Endpoint de desenvolvimento mapeado: POST /api/v1/dev/billing/complete-checkout (só disponível em Development com Billing:Provider=Fake).");

        app.MapPost("/api/v1/dev/billing/complete-checkout", async (
            ClaimsPrincipal user,
            Fecha11.Modules.Subscriptions.Application.FakeBillingGateway fake,
            Fecha11.Modules.Subscriptions.Application.SubscriptionUseCases subscriptions,
            CancellationToken cancellationToken) =>
        {
            var userId = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
            var subscriptionId = fake.StartSubscription(userId);
            var (body, signature) = fake.CreateSignedEvent(
                Fecha11.Modules.Subscriptions.Application.BillingEventTypes.CheckoutCompleted, subscriptionId, userId);
            await subscriptions.HandleWebhookAsync(body, signature, cancellationToken);
            return Results.NoContent();
        }).RequireAuthorization(Fecha11.Shared.Authorization.Policies.EmailVerified);
    }

    // Endpoint de desenvolvimento (spec 0015): serve os bytes gravados no
    // `FakeImageStorage`, para a <img> da capa carregar no navegador/E2E.
    app.Logger.LogWarning(
        "Endpoint de desenvolvimento mapeado: GET /api/v1/dev/images/<chave> (só disponível em Development).");

    app.MapGet("/api/v1/dev/images/{**key}", (string key, Fecha11.Modules.Media.Infrastructure.FakeImageStorage storage) =>
        storage.TryGet(key) is { } stored
            ? Results.File(stored.Content, stored.ContentType)
            : Results.NotFound());

    // Endpoint de desenvolvimento (spec 0019): expõe o último e-mail de
    // notificação capturado pelo `FakeNotificationEmailSender`.
    app.Logger.LogWarning(
        "Endpoint de desenvolvimento mapeado: GET /api/v1/dev/last-notification-email (só disponível em Development).");

    app.MapGet("/api/v1/dev/last-notification-email", (string to, FakeNotificationEmailSender sender) =>
        sender.TryGetLast(to, out var email)
            ? Results.Ok(new { to, subject = email.Subject, html = email.HtmlBody, text = email.TextBody })
            : Results.NotFound());

    // Endpoint de desenvolvimento (spec 0019): roda uma rodada do job de e-mail
    // de notificações no lugar do recorrente, para os testes E2E.
    app.Logger.LogWarning(
        "Endpoint de desenvolvimento mapeado: POST /api/v1/dev/run-notification-emails (só disponível em Development).");

    app.MapPost("/api/v1/dev/run-notification-emails", async (IServiceScopeFactory scopeFactory, CancellationToken cancellationToken) =>
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SendNotificationEmailsJob>().ExecuteAsync(cancellationToken);

        return Results.NoContent();
    });

    // Endpoint de desenvolvimento (spec 0021): desloca uma ocorrência para o passado
    // (início há 3 h, término há 1 h) para os testes E2E de avaliação, já que criar
    // partida exige data futura.
    app.MapPost("/api/v1/dev/occurrences/{id:guid}/move-to-past", async (
        Guid id,
        Fecha11.Api.Infrastructure.Fecha11DbContext db,
        TimeProvider clock,
        CancellationToken cancellationToken) =>
    {
        var now = clock.GetUtcNow();
        var updated = await db.Set<Fecha11.Modules.Matches.Domain.MatchOccurrence>()
            .Where(occurrence => occurrence.Id == id)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(occurrence => occurrence.StartsAt, now.AddHours(-3))
                    .SetProperty(occurrence => occurrence.EndsAt, now.AddHours(-1)),
                cancellationToken);

        return updated == 0 ? Results.NotFound() : Results.NoContent();
    });

    // Endpoints de desenvolvimento (spec 0020): último push capturado por
    // usuário (via endpoints das assinaturas dele) e uma rodada do job de push.
    app.Logger.LogWarning(
        "Endpoints de desenvolvimento mapeados: GET /api/v1/dev/last-push e POST /api/v1/dev/run-notification-pushes (só disponíveis em Development).");

    app.MapGet("/api/v1/dev/last-push", async (
        Guid userId,
        Fecha11.Modules.Notifications.Infrastructure.PushSending.FakeWebPushSender sender,
        IServiceScopeFactory scopeFactory,
        CancellationToken cancellationToken) =>
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Microsoft.EntityFrameworkCore.DbContext>();
        var endpoints = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.ToListAsync(
            db.Set<Fecha11.Modules.Notifications.Domain.PushSubscription>()
                .Where(subscription => subscription.UserId == userId)
                .Select(subscription => subscription.Endpoint),
            cancellationToken);
        var last = sender.GetAll().LastOrDefault(push => endpoints.Contains(push.Target.Endpoint));

        return last is null
            ? Results.NotFound()
            : Results.Content(last.PayloadJson, "application/json");
    });

    app.MapPost("/api/v1/dev/run-notification-pushes", async (IServiceScopeFactory scopeFactory, CancellationToken cancellationToken) =>
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SendNotificationPushesJob>().ExecuteAsync(cancellationToken);

        return Results.NoContent();
    });
}

app.Run();

// Torna `Program` acessível ao `WebApplicationFactory<Program>` dos testes de
// integração (`Fecha11.Api.Tests`) — padrão para apps com top-level statements.
public partial class Program;
