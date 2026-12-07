namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// Status da partida (série). Default <see cref="Active"/>;
/// <see cref="Cancelled"/> só via <c>POST .../cancel</c> (R9, fatia 2) — nunca
/// exclusão física.
/// </summary>
public enum MatchStatus
{
    Active,
    Cancelled,
}
