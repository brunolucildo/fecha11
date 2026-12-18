namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// De onde vem a capa da partida (spec 0015). Persistido como texto.
/// <see cref="None"/> usa o fallback da marca; <see cref="Upload"/> aponta para
/// um objeto no storage (<c>CoverImageKey</c>). A capa vem só do que o usuário
/// envia: a foto do Google Places foi retirada do produto (ADR 0039).
/// </summary>
public enum MatchCoverImageSource
{
    None,
    Upload,
}
