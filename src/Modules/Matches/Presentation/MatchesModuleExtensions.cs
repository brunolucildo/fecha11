using Fecha11.Modules.Matches.Application;
using Fecha11.Shared.Contracts.Matches;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Fecha11.Modules.Matches.Presentation;

public static class MatchesModuleExtensions
{
    /// <summary>Registra os serviços e controllers do módulo Matches no host.</summary>
    public static IServiceCollection AddMatchesModule(this IServiceCollection services)
    {
        // Nenhum módulo registra TimeProvider no projeto hoje — registrado
        // aqui para o módulo Matches ficar correto mesmo se usado isoladamente
        // (não depender de um registro transitivo de outro módulo).
        services.TryAddSingleton(TimeProvider.System);

        // Capa (spec 0015): sem storage configurado toda capa cai no fallback; o host
        // sobrescreve este registro com a base pública do bucket.
        services.TryAddSingleton(new CoverImageUrlOptions(null));
        services.TryAddSingleton<CoverImageUrlBuilder>();

        services.AddScoped<CreateMatchUseCase>();
        services.AddScoped<UpdateMatchUseCase>();
        services.AddScoped<CancelMatchUseCase>();
        services.AddScoped<RegenerateShareCodeUseCase>();
        services.AddScoped<UpdateOccurrenceUseCase>();
        services.AddScoped<CancelOccurrenceUseCase>();
        services.AddScoped<UpdateSeriesUseCase>();
        services.AddScoped<CancelSeriesUseCase>();
        services.AddScoped<ListMatchesUseCase>();
        services.AddScoped<SearchMatchLocationUseCase>();
        services.AddScoped<GetMatchDetailsUseCase>();
        services.AddScoped<GetMatchPreviewUseCase>();
        services.AddScoped<GetSharedMatchUseCase>();
        services.AddScoped<ListMyMatchesUseCase>();
        services.AddScoped<UploadMatchImageUseCase>();
        services.AddScoped<RemoveMatchImageUseCase>();
        services.AddScoped<LookupPlaceImageUseCase>();
        services.AddScoped<SelectPlaceImageUseCase>();
        services.AddScoped<GetPlaceImageUseCase>();
        services.TryAddSingleton(new PlaceSelectionTokenOptions(TimeSpan.FromMinutes(10)));
        services.AddSingleton<PlaceSelectionTokens>();

        // Contratos consumidos pelo módulo Reservations (spec 0010).
        services.AddScoped<OccurrenceInfoProvider>();
        services.AddScoped<IOccurrenceInfoProvider>(sp => sp.GetRequiredService<OccurrenceInfoProvider>());
        services.AddScoped<IOccurrenceSeatGate, OccurrenceSeatGate>();

        // Contrato consumido por Reservations em "Minhas Partidas" (spec 0012).
        services.AddScoped<IOccurrenceSummaryLookup, OccurrenceSummaryLookup>();
        services.AddScoped<IPlayerStatisticsSource, PlayerStatisticsSource>();

        // Contrato consumido por Notifications no lembrete de partida (spec 0018).
        services.AddScoped<IOccurrenceScheduleLookup, OccurrenceScheduleLookup>();

        return services;
    }
}
