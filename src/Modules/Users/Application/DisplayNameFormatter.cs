namespace Fecha11.Modules.Users.Application;

/// <summary>
/// Formata o nome de exibição público (R6 — `.specs/0005-user-profile-preferences.md`):
/// primeiro nome + inicial do último sobrenome + ".". Função pura, sem
/// dependência de infraestrutura — testável isoladamente.
///
/// Exemplos: "Rafael Mendes" → "Rafael M."; "Érica Ávila" → "Érica Á.";
/// nome de uma só palavra retorna como está.
/// </summary>
public static class DisplayNameFormatter
{
    public static string Format(string fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            // Defesa em profundidade — não deveria acontecer, pois FullName é
            // obrigatório desde o cadastro (spec 0002). Nunca lança.
            return fullName;
        }

        var parts = fullName.Trim().Split(
            (char[]?)null,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (parts.Length <= 1)
        {
            return fullName.Trim();
        }

        var firstName = parts[0];
        var lastWord = parts[^1];
        var lastInitial = char.ToUpperInvariant(lastWord[0]);

        return $"{firstName} {lastInitial}.";
    }
}
