using Fecha11.Modules.Media.Infrastructure;
using Fecha11.Shared.Contracts.Media;

namespace Fecha11.Api.Infrastructure;

/// <summary>Registro do cliente HTTP tipado do Supabase Storage (spec 0015/0034).</summary>
public static class SupabaseImageStorageRegistration
{
    /// <summary>
    /// Registra <see cref="IImageStorage"/> como cliente tipado com timeout de 10 s e SEM os loggers
    /// padrão do <c>IHttpClientFactory</c>: eles registrariam a URI completa do objeto
    /// (<c>.../avatars/{guid}.jpg</c>), e a foto de perfil é dado pessoal (R11).
    /// </summary>
    public static IHttpClientBuilder AddSupabaseImageStorageClient(this IServiceCollection services) =>
        services
            .AddHttpClient<IImageStorage, SupabaseImageStorage>(client => client.Timeout = TimeSpan.FromSeconds(10))
            .RemoveAllLoggers();
}
