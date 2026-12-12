using Fecha11.Modules.Matches.Domain;

namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Imagem de capa padrão (R7, spec 0006): usada quando a partida não tem capa
/// própria (<see cref="MatchCoverImageSource.None"/>) e também quando a capa é
/// uma foto do Google, que só é exibida na tela de detalhes (spec 0015, D7).
/// URL relativa, servida pelo front, não pela API.
/// </summary>
public static class MatchCoverImage
{
    public const string FallbackUrl = "/brand/match-cover-fallback.svg";
}

/// <summary>
/// Configuração do <see cref="CoverImageUrlBuilder"/>. <see cref="PublicBaseUrl"/> é a base
/// pública de leitura do bucket (sem barra final); <c>null</c> = sem storage configurado,
/// toda capa cai no fallback. O host sobrescreve o registro padrão (spec 0015, Fatia 2).
/// </summary>
public sealed record CoverImageUrlOptions(string? PublicBaseUrl);

/// <summary>
/// Único ponto que decide o <c>coverImageUrl</c> de uma resposta (spec 0015): só
/// <see cref="MatchCoverImageSource.Upload"/> com chave e base configurada vira URL do
/// storage; <c>None</c> e <c>GooglePlace</c> usam o fallback (a foto do Google nunca sai
/// em cards, listagem nem preview — termos do Google, sem atribuição do autor).
/// </summary>
public sealed class CoverImageUrlBuilder(CoverImageUrlOptions options)
{
    public string Build(MatchCoverImageSource source, string? key)
    {
        if (source == MatchCoverImageSource.Upload
            && !string.IsNullOrEmpty(key)
            && !string.IsNullOrEmpty(options.PublicBaseUrl))
        {
            return $"{options.PublicBaseUrl!.TrimEnd('/')}/{key}";
        }

        return MatchCoverImage.FallbackUrl;
    }
}
