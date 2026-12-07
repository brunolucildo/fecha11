using Fecha11.Modules.Users.Application;

namespace Fecha11.Api.Tests.Users;

/// <summary>
/// Testes unitários (sem banco) de <see cref="DisplayNameFormatter.Format"/> —
/// R6 da spec 0005 (`.specs/0005-user-profile-preferences.md`): primeiro nome +
/// inicial do último sobrenome + ".".
/// </summary>
public sealed class DisplayNameFormatterTests
{
    [Theory]
    [InlineData("Rafael Mendes", "Rafael M.")]
    [InlineData("Ana Maria Souza Lima", "Ana L.")]          // usa a inicial da ÚLTIMA palavra, não da segunda
    [InlineData("  Rafael   Mendes  ", "Rafael M.")]         // espaços extras, internos e nas pontas
    [InlineData("Érica Ávila", "Érica Á.")]                  // inicial acentuada preservada
    [InlineData("Rafael\tMendes", "Rafael M.")]              // separador que não é espaço
    public void Multi_word_name_becomes_first_name_plus_last_initial(string fullName, string expected)
    {
        Assert.Equal(expected, DisplayNameFormatter.Format(fullName));
    }

    [Theory]
    [InlineData("Rafael", "Rafael")]
    [InlineData("  Rafael  ", "Rafael")]                     // uma palavra com espaços: devolve sem espaços nas pontas
    public void Single_word_name_is_returned_as_is(string fullName, string expected)
    {
        Assert.Equal(expected, DisplayNameFormatter.Format(fullName));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_or_whitespace_only_name_is_returned_without_throwing(string fullName)
    {
        var result = DisplayNameFormatter.Format(fullName);

        Assert.Equal(fullName, result);
    }
}
