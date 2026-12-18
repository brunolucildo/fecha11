using System.Security.Cryptography;

namespace Fecha11.Modules.Matches.Domain;

/// <summary>
/// Gera e valida o código curto do link compartilhável de uma partida (spec 0038):
/// 8 símbolos de um alfabeto de 31 caracteres, sem os ambíguos <c>0 o 1 l i</c>.
/// </summary>
public static class ShareCodeGenerator
{
    /// <summary>Alfabeto fixo, em minúsculas.</summary>
    public const string Alphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    /// <summary>Tamanho do código.</summary>
    public const int Length = 8;

    /// <summary>Sorteia um código com <see cref="RandomNumberGenerator"/> (criptograficamente aleatório).</summary>
    public static string Generate()
    {
        return string.Create(Length, 0, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            }
        });
    }

    /// <summary>Verdadeiro se o texto tem exatamente <see cref="Length"/> símbolos, todos do alfabeto.</summary>
    public static bool IsValidFormat(string? code)
    {
        return code is { Length: Length } && code.All(c => Alphabet.Contains(c));
    }

    /// <summary>Remove espaços nas pontas e converte para minúsculas.</summary>
    public static string Normalize(string? code)
    {
        return (code ?? string.Empty).Trim().ToLowerInvariant();
    }
}
