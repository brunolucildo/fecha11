namespace Fecha11.Modules.Matches.Infrastructure;

/// <summary>
/// Chave do Google Maps Geocoding API, lida uma vez de
/// <c>GOOGLE_MAPS_API_KEY</c> (já validada pelo fail-closed em
/// <c>Program.cs</c>) e registrada como singleton — <see cref="GoogleMapsAddressGeocoder"/>
/// recebe por injeção de construtor. A chave vai na query string da chamada
/// ao Google (não num header), por isso não é um <c>DefaultRequestHeaders</c>
/// do <c>HttpClient</c>.
/// </summary>
public sealed record GoogleMapsGeocodingOptions(string ApiKey);
