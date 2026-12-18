using Fecha11.Modules.Matches.Domain;
using Fecha11.Shared.Contracts.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fecha11.Modules.Matches.Application;

public enum PlaceImageOutcome
{
    Ok,
    NotFound,
    Forbidden,
    MatchCancelled,
    MatchEnded,
    CoverConflict,
    PlaceImageNotFound,
    PlaceUnavailable,
    InvalidSelection,
    PlaceImageAlreadyUsed,
}

public sealed record PlaceLookupResult(PlaceImageOutcome Outcome, PlaceImage? Image = null, string? SelectionToken = null);

public sealed record PlaceSelectResult(PlaceImageOutcome Outcome, string? CoverImageUrl = null);

/// <summary>
/// "Usar imagem do local" — passo 1 (R3, R4; spec 0015): procura a foto pelo <b>endereço</b> da
/// partida e devolve a sugestão com um <c>selectionToken</c>; nada é gravado. Ordem
/// <c>404 → 403 → 409</c>, só o organizador.
/// </summary>
public sealed class LookupPlaceImageUseCase(
    DbContext dbContext,
    IPlaceImageProvider provider,
    PlaceSelectionTokens tokens,
    TimeProvider timeProvider,
    ILogger<LookupPlaceImageUseCase> logger)
{
    public async Task<PlaceLookupResult> ExecuteAsync(Guid matchId, Guid organizerId, CancellationToken cancellationToken)
    {
        var (failure, snapshot) = await MatchCoverChange.LoadAsync(dbContext, timeProvider, matchId, organizerId, cancellationToken);
        if (failure is { } outcome)
        {
            return new PlaceLookupResult(PlaceImageUseCaseMapping.From(outcome));
        }

        // "Usar imagem do local" é de uma vez por partida: bloqueia antes de qualquer chamada ao Google.
        if (snapshot!.PlaceImageUsed)
        {
            return new PlaceLookupResult(PlaceImageOutcome.PlaceImageAlreadyUsed);
        }

        var location = await dbContext.Set<MatchLocation>()
            .AsNoTracking()
            .Where(l => l.Id == matchId)
            .Select(l => new { l.AddressStreet, l.AddressNeighborhood, l.AddressCity, l.AddressState, l.AddressZipCode })
            .FirstOrDefaultAsync(cancellationToken);
        if (location is null)
        {
            return new PlaceLookupResult(PlaceImageOutcome.PlaceImageNotFound);
        }

        var query = $"{location.AddressStreet}, {location.AddressNeighborhood}, {location.AddressCity} - {location.AddressState}, {location.AddressZipCode}, Brasil";

        PlaceImage? image;
        try
        {
            image = await provider.FindByAddressAsync(query, cancellationToken);
        }
        catch (PlaceImageUnavailableException ex)
        {
            logger.LogWarning(ex, "Busca de foto do local indisponível para a partida {MatchId}.", matchId);
            return new PlaceLookupResult(PlaceImageOutcome.PlaceUnavailable);
        }

        return image is null
            ? new PlaceLookupResult(PlaceImageOutcome.PlaceImageNotFound)
            : new PlaceLookupResult(PlaceImageOutcome.Ok, image, tokens.Create(matchId, organizerId, image.PlaceId));
    }
}

/// <summary>
/// "Usar imagem do local" — passo 2 (R3, R4, R7; spec 0015): confirma a sugestão. Aceita só o
/// <c>selectionToken</c>; troca a capa para <c>GooglePlace</c> (só o <c>place_id</c> é gravado) por
/// compare-and-set e apaga o objeto próprio antigo depois do commit.
/// </summary>
public sealed class SelectPlaceImageUseCase(
    DbContext dbContext,
    IImageStorage storage,
    PlaceSelectionTokens tokens,
    CoverImageUrlBuilder urlBuilder,
    TimeProvider timeProvider,
    ILogger<SelectPlaceImageUseCase> logger)
{
    public async Task<PlaceSelectResult> ExecuteAsync(Guid matchId, Guid organizerId, string? selectionToken, CancellationToken cancellationToken)
    {
        var (failure, snapshot) = await MatchCoverChange.LoadAsync(dbContext, timeProvider, matchId, organizerId, cancellationToken);
        if (failure is { } outcome)
        {
            return new PlaceSelectResult(PlaceImageUseCaseMapping.From(outcome));
        }

        if (snapshot!.PlaceImageUsed)
        {
            return new PlaceSelectResult(PlaceImageOutcome.PlaceImageAlreadyUsed);
        }

        var placeId = tokens.ReadPlaceId(selectionToken, matchId, organizerId);
        if (placeId is null)
        {
            return new PlaceSelectResult(PlaceImageOutcome.InvalidSelection);
        }

        var swapped = await MatchCoverChange.TrySwapAsync(
            dbContext, matchId, snapshot!, MatchCoverImageSource.GooglePlace, null, placeId, cancellationToken,
            consumePlaceImageRight: true);
        if (!swapped)
        {
            return new PlaceSelectResult(PlaceImageOutcome.CoverConflict);
        }

        if (snapshot!.Source == MatchCoverImageSource.Upload)
        {
            await MatchCoverChange.TryDeleteAsync(storage, logger, snapshot.Key);
        }

        return new PlaceSelectResult(PlaceImageOutcome.Ok, urlBuilder.Build(MatchCoverImageSource.GooglePlace, null));
    }
}

/// <summary>
/// Foto do Google exibida nos detalhes (R4, D7): busca de novo a foto e a atribuição a partir do
/// <c>place_id</c> guardado — a URL é temporária e a atribuição é por foto, então nada disso é
/// persistido. Qualquer usuário autenticado que já pode ver os detalhes.
/// </summary>
public sealed class GetPlaceImageUseCase(DbContext dbContext, IPlaceImageProvider provider, ILogger<GetPlaceImageUseCase> logger)
{
    public async Task<(PlaceImageOutcome Outcome, PlaceImage? Image)> ExecuteAsync(Guid matchId, CancellationToken cancellationToken)
    {
        var match = await dbContext.Set<Match>()
            .AsNoTracking()
            .Where(m => m.Id == matchId)
            .Select(m => new { m.CoverImageSource, m.CoverPlaceId })
            .FirstOrDefaultAsync(cancellationToken);

        if (match is null)
        {
            return (PlaceImageOutcome.NotFound, null);
        }

        if (match.CoverImageSource != MatchCoverImageSource.GooglePlace || string.IsNullOrEmpty(match.CoverPlaceId))
        {
            return (PlaceImageOutcome.PlaceImageNotFound, null);
        }

        try
        {
            var image = await provider.GetByPlaceIdAsync(match.CoverPlaceId, cancellationToken);
            return image is null ? (PlaceImageOutcome.PlaceImageNotFound, null) : (PlaceImageOutcome.Ok, image);
        }
        catch (PlaceImageUnavailableException ex)
        {
            logger.LogWarning(ex, "Foto do local indisponível para a partida {MatchId}.", matchId);
            return (PlaceImageOutcome.PlaceUnavailable, null);
        }
    }
}

internal static class PlaceImageUseCaseMapping
{
    public static PlaceImageOutcome From(MatchCoverOutcome outcome) => outcome switch
    {
        MatchCoverOutcome.NotFound => PlaceImageOutcome.NotFound,
        MatchCoverOutcome.Forbidden => PlaceImageOutcome.Forbidden,
        MatchCoverOutcome.MatchCancelled => PlaceImageOutcome.MatchCancelled,
        MatchCoverOutcome.MatchEnded => PlaceImageOutcome.MatchEnded,
        _ => PlaceImageOutcome.CoverConflict,
    };
}
