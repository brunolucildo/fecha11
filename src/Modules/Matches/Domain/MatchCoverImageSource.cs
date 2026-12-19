namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// De onde vem a capa da partida (spec 0015). Persistido como texto.
/// <see cref="None"/> usa o fallback da marca; <see cref="Upload"/> aponta para
/// um objeto no storage (<c>CoverImageKey</c>). A capa vem só do que o usuário
/// envia (ADR 0039); o valor legado de origem externa foi convertido em
/// <see cref="None"/> pela migration <c>RemoveGooglePlaceCover</c>.
/// </summary>
public enum MatchCoverImageSource
{
    None,
    Upload,
}
