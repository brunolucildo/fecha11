using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Fecha11.Modules.Messages.Application;

/// <summary>Higienização e validação do texto de uma mensagem (spec 0027, D10).</summary>
public static partial class MessageText
{
    public const int MaxLength = 2000;

    /// <summary>
    /// Normaliza <c>\r\n</c> para <c>\n</c>, mantém só <c>\n</c> entre os controles (os demais, e os caracteres de
    /// formato Unicode como bidi e largura zero, viram espaço ou somem), colapsa 3+ quebras em 2 e aparta as pontas.
    /// Devolve <c>null</c> quando o resultado é vazio ou maior que <see cref="MaxLength"/>.
    /// </summary>
    public static string? Clean(string? raw, int maxLength = MaxLength)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        var builder = new StringBuilder(raw.Length);
        var text = raw.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');

        foreach (var ch in text)
        {
            var category = char.GetUnicodeCategory(ch);
            if (ch == '\n')
            {
                builder.Append('\n');
            }
            else if (category == UnicodeCategory.Format)
            {
                continue;
            }
            else if (char.IsControl(ch) || category is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                builder.Append(' ');
            }
            else
            {
                builder.Append(ch);
            }
        }

        var cleaned = TooManyBreaks().Replace(builder.ToString(), "\n\n").Trim();

        return cleaned.Length == 0 || cleaned.Length > maxLength ? null : cleaned;
    }

    [GeneratedRegex("\n{3,}")]
    private static partial Regex TooManyBreaks();
}
