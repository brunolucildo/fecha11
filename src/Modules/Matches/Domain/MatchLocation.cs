using NetTopologySuite.Geometries;

namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// Localização da partida — 1–1 por <see cref="Id"/> compartilhado com
/// <see cref="Match"/> (mesmo padrão de <c>UserProfile</c>/<c>UserPreference</c>
/// na spec 0005). Nunca pré-preenchida a partir do endereço residencial do
/// organizador (`.docs/SECURITY.md`) — o formulário de criação sempre começa
/// vazio.
///
/// Débito arquitetural aceito (mesmo molde do ADR 0008 para EF Core em
/// Application): <see cref="Coordinates"/> é um <see cref="Point"/> do
/// NetTopologySuite no Domain, divergindo de "Domain não depende de nada"
/// (`.docs/ARCHITECTURE.md`) — necessário para que a spec 0008 possa traduzir
/// funções espaciais (<c>Distance</c>, <c>IsWithinDistance</c>) em LINQ sobre
/// a própria propriedade.
/// </summary>
public sealed class MatchLocation
{
    /// <summary>Mesmo <see cref="Guid"/> de <see cref="Match.Id"/> — <c>ValueGeneratedNever</c>.</summary>
    public Guid Id { get; set; }

    /// <summary>Rua/logradouro e número juntos (ex.: "Rua Augusta, 123").</summary>
    public required string AddressStreet { get; set; }

    public required string AddressNeighborhood { get; set; }

    public required string AddressCity { get; set; }

    /// <summary>Validada contra <c>Fecha11.Shared.Geography.BrazilianStates</c>.</summary>
    public required string AddressState { get; set; }

    /// <summary>Só dígitos, 8 caracteres.</summary>
    public required string AddressZipCode { get; set; }

    /// <summary>
    /// Computado pelo back-end via <c>IAddressGeocoder</c> a partir dos campos
    /// de endereço acima (R11) — o organizador nunca envia latitude/longitude
    /// diretamente. Construído como <c>new Point(x: longitude, y: latitude) { SRID = 4326 }</c>
    /// — ordem importa: <see cref="Point"/> usa <c>X</c> = longitude,
    /// <c>Y</c> = latitude.
    /// </summary>
    public required Point Coordinates { get; set; }
}
