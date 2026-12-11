namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// Padrão de repetição pedido na criação de uma partida (spec 0013). Não é
/// persistido: a série é o <see cref="Match"/> com N
/// <see cref="MatchOccurrence"/> já geradas.
/// </summary>
public enum RecurrenceType
{
    Single,
    Daily,
    Weekly,
    Biweekly,
    Monthly,
}
