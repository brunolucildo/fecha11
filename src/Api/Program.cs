using Fecha11.Api.Infrastructure;
using Fecha11.Modules.Administration.Presentation;
using Fecha11.Modules.Discovery.Presentation;
using Fecha11.Modules.Identity.Presentation;
using Fecha11.Modules.Matches.Presentation;
using Fecha11.Modules.Media.Presentation;
using Fecha11.Modules.Notifications.Presentation;
using Fecha11.Modules.Reservations.Presentation;
using Fecha11.Modules.Users.Presentation;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

builder.Services.AddControllers();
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

builder.Services
    .AddIdentityModule()
    .AddUsersModule()
    .AddMatchesModule()
    .AddReservationsModule()
    .AddDiscoveryModule()
    .AddNotificationsModule()
    .AddMediaModule()
    .AddAdministrationModule();

var app = builder.Build();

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

app.UseAuthorization();

app.MapControllers();

app.Run();

// Torna `Program` acessível ao `WebApplicationFactory<Program>` dos testes de
// integração (`Fecha11.Api.Tests`) — padrão para apps com top-level statements.
public partial class Program;
