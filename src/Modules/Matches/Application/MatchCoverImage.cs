namespace Fecha11.Modules.Matches.Application;

/// <summary>
/// Imagem de capa padrão (R7, spec 0006) — não há upload real ainda (P1), nem
/// coluna persistida: a URL de capa é sempre esta constante, incluída só na
/// resposta da API. URL relativa (<c>/brand/match-cover-fallback.svg</c>),
/// servida pelo front, não pela API.
/// </summary>
public static class MatchCoverImage
{
    public const string FallbackUrl = "/brand/match-cover-fallback.svg";
}
