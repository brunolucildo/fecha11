namespace Fecha11.Modules.Matches.Application;

/// <summary>Tipos de chamada à Places API contados separadamente (cada um tem a sua franquia gratuita no Google).</summary>
public static class PlacesCallKind
{
    public const string Search = "search";
    public const string Details = "details";
    public const string Photo = "photo";
}

/// <summary>
/// Teto mensal de chamadas à Places API, para nunca passar da franquia gratuita (spec 0015).
/// A chamada só sai se a reserva der certo; a reserva é feita <b>antes</b> e nunca devolvida,
/// então uma chamada que falha também conta (o Google pode cobrá-la).
/// </summary>
public interface IPlacesCallBudget
{
    /// <summary>Reserva uma chamada do tipo informado; <c>false</c> = teto do mês atingido (não chamar o Google).</summary>
    Task<bool> TryReserveAsync(string kind, CancellationToken cancellationToken);
}

/// <summary>Limite mensal por tipo de chamada (sempre abaixo da menor franquia gratuita, 1.000).</summary>
public sealed record PlacesCallBudgetOptions(int MonthlyLimitPerKind)
{
    /// <summary>A menor franquia gratuita mensal por SKU é 1.000 (Enterprise); o teto nunca pode chegar nela.</summary>
    public const int MaxAllowed = 999;

    public const int Default = 900;
}
