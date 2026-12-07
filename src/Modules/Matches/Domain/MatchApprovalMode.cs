namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// Modo de aprovação de reserva da partida (R6, spec 0006) — sem default
/// silencioso: ausência/valor inválido no request é <c>400</c>, nunca cai
/// silenciosamente em <see cref="Manual"/> (ver <c>CreateMatchRequest.ApprovalMode</c>,
/// recebido como <c>string</c> justamente para não permitir isso).
/// </summary>
public enum MatchApprovalMode
{
    Manual,
    Automatic,
}
