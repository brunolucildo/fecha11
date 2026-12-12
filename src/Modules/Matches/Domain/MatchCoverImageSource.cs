namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// De onde vem a capa da partida (spec 0015). Persistido como texto.
/// <see cref="None"/> usa o fallback da marca; <see cref="Upload"/> aponta para
/// um objeto no storage (<c>CoverImageKey</c>); <see cref="GooglePlace"/>
/// guarda só o <c>place_id</c> (<c>CoverPlaceId</c>) — a foto do Google nunca é
/// copiada nem persistida (termos do Google Maps Platform).
/// </summary>
public enum MatchCoverImageSource
{
    None,
    Upload,
    GooglePlace,
}
