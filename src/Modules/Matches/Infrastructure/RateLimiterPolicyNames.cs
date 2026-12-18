namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>
/// Nomes das policies de rate limiting (<c>Microsoft.AspNetCore.RateLimiting</c>,
/// nativo do framework) usadas pelos endpoints do módulo Matches.
/// Compartilhado entre <c>Program.cs</c> (onde a policy é definida) e
/// <c>MatchesController</c> (onde é aplicada via <c>[EnableRateLimiting]</c>).
///
/// Classe própria do módulo Matches — <b>não</b> reaproveita nem estende
/// <c>Fecha11.Modules.Identity.Infrastructure.RateLimiterPolicyNames</c>, o
/// que faria o módulo Matches referenciar o módulo Identity, violando a regra
/// de dependência entre módulos (ADR 0003/0007). O nome da classe é igual por
/// convenção, mas cada módulo tem a sua.
/// </summary>
public static class RateLimiterPolicyNames
{
    /// <summary>
    /// Janela fixa, limite configurável (<c>RateLimiting:MatchMutations:PermitLimit</c>)
    /// por IP — aplicada só a <c>POST</c>/<c>PATCH /api/v1/matches</c> (não a
    /// <c>cancel</c>, que não chama o Google Maps): cada requisição bem-sucedida
    /// de validação chama a Geocoding API, que é paga/tem cota — sem limite,
    /// um uso abusivo (ou bug no front) geraria custo e poderia estourar a
    /// cota.
    /// </summary>
    public const string MatchMutations = "MatchMutations";

    /// <summary>
    /// Janela fixa, limite configurável (<c>RateLimiting:LocationSearch:PermitLimit</c>),
    /// aplicada só a <c>POST /api/v1/matches/search-location</c> (busca manual
    /// de endereço, R2, spec 0008 — fatia 1b): toda chamada bem-sucedida de
    /// validação chama a Google Maps Geocoding API, que é paga/tem cota —
    /// mesmo risco de <see cref="MatchMutations"/>, orçamento próprio para não
    /// disputar com criação/edição de partida. Particionada por usuário
    /// autenticado (claim <c>NameIdentifier</c>), com IP só como fallback
    /// (<c>Program.cs</c>) — diferente de <see cref="MatchMutations"/>, que
    /// particiona só por IP: evita que uma operadora com CGNAT (muitos
    /// usuários atrás do mesmo IP) penalize todo mundo junto.
    /// </summary>
    public const string LocationSearch = "LocationSearch";

    /// <summary>
    /// Janela fixa, limite <b>generoso</b> e configurável
    /// (<c>RateLimiting:MatchPreview:PermitLimit</c>), por IP, aplicada só a
    /// <c>GET /api/v1/matches/{id}/preview</c> (anônimo, R7, spec 0009 —
    /// fatia 1b). Quem chama é o servidor do Next (um IP só, sem repasse do IP
    /// do bot de preview), então o limite só protege o back de abuso direto;
    /// o front cacheia o fetch para não esgotá-lo.
    /// </summary>
    public const string MatchPreview = "MatchPreview";

    /// <summary>
    /// Janela fixa de 1 min por IP, limite configurável
    /// (<c>RateLimiting:PublicShare:PermitLimit</c>, padrão 300), aplicada só a
    /// <c>GET /api/v1/matches/share/{code}</c> (anônimo, spec 0038). Quem chama é o
    /// servidor do Next (um IP só), então o front valida o formato do código antes
    /// de chamar a API para não esgotar a cota compartilhada.
    /// </summary>
    public const string PublicShare = "PublicShare";

    /// <summary>
    /// Janela fixa por usuário autenticado (IP como fallback), limite configurável
    /// (<c>RateLimiting:ShareCodeRegeneration:PermitLimit</c>, padrão 10/min), aplicada a
    /// <c>POST /api/v1/matches/{id}/share-code/regenerate</c> (spec 0038, R18).
    /// </summary>
    public const string ShareCodeRegeneration = "ShareCodeRegeneration";

    /// <summary>
    /// Janela fixa por usuário autenticado (IP como fallback), limite configurável
    /// (<c>RateLimiting:ImageUploads:PermitLimit</c>, padrão 10/min): upload e remoção de capa
    /// (spec 0015) processam imagem (CPU/memória) e escrevem no storage.
    /// </summary>
    public const string ImageUploads = "ImageUploads";

    /// <summary>
    /// Janela fixa por usuário (IP como fallback), <c>RateLimiting:PlaceLookups:PermitLimit</c>
    /// (padrão 10/min): <c>place-lookup</c> e <c>PUT place</c> (chamam a Places API, paga).
    /// </summary>
    public const string PlaceLookups = "PlaceLookups";

    /// <summary>
    /// Janela fixa por usuário (IP como fallback), <c>RateLimiting:PlaceImage:PermitLimit</c>
    /// (padrão 60/min): <c>GET place-image</c> dos detalhes (chama a Places API, paga).
    /// </summary>
    public const string PlaceImage = "PlaceImage";

    /// <summary>
    /// Janela fixa por IP, <c>RateLimiting:PublicMatchList:PermitLimit</c> (padrão 60/min), em
    /// <c>GET /api/v1/matches</c> (spec 0031, R5). Só conta requisições não autenticadas: com
    /// identidade válida não há limite; token inválido continua anônimo e consome a cota do IP
    /// (a partição nunca depende da mera presença do cabeçalho <c>Authorization</c>).
    /// </summary>
    public const string PublicMatchList = "PublicMatchList";
}
