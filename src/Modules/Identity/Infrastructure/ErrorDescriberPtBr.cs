using Microsoft.AspNetCore.Identity;

namespace Fecha11.Modules.Identity.Infrastructure;

/// <summary>
/// Mensagens do Identity em PT-BR, no tom de <c>.docs/BRAND.md</c>. Cobre,
/// por ora, só as mensagens de duplicidade (R2) e de política de senha (R3)
/// usadas pelo endpoint de cadastro desta fatia — as demais mensagens do
/// Identity continuam com o texto padrão até serem necessárias (sem
/// abstração especulativa, <c>.docs/DEVELOPMENT.md</c>).
/// </summary>
public sealed class ErrorDescriberPtBr : IdentityErrorDescriber
{
    public override IdentityError DuplicateUserName(string userName) => new()
    {
        Code = nameof(DuplicateUserName),
        Description = "Este e-mail já está cadastrado.",
    };

    public override IdentityError DuplicateEmail(string email) => new()
    {
        Code = nameof(DuplicateEmail),
        Description = "Este e-mail já está cadastrado.",
    };

    /// <summary>
    /// Alcançável apenas em teoria: `UserName = Email` (ver
    /// `RegisterUserUseCase`) com `AllowedUserNameCharacters = null`
    /// (`IdentityModuleExtensions`) e o e-mail já validado por
    /// `[EmailAddress]` antes de chegar aqui. Mantido para nunca vazar a
    /// mensagem padrão em inglês do Identity, caso algum caminho futuro
    /// chame `CreateAsync` sem passar pela validação do request.
    /// </summary>
    public override IdentityError InvalidUserName(string? userName) => new()
    {
        Code = nameof(InvalidUserName),
        Description = "E-mail inválido.",
    };

    public override IdentityError InvalidEmail(string? email) => new()
    {
        Code = nameof(InvalidEmail),
        Description = "E-mail inválido.",
    };

    public override IdentityError PasswordTooShort(int length) => new()
    {
        Code = nameof(PasswordTooShort),
        Description = $"A senha precisa ter no mínimo {length} caracteres.",
    };

    public override IdentityError PasswordRequiresNonAlphanumeric() => new()
    {
        Code = nameof(PasswordRequiresNonAlphanumeric),
        Description = "A senha precisa ter pelo menos um caractere especial (não alfanumérico).",
    };

    public override IdentityError PasswordRequiresDigit() => new()
    {
        Code = nameof(PasswordRequiresDigit),
        Description = "A senha precisa ter pelo menos um número.",
    };

    public override IdentityError PasswordRequiresLower() => new()
    {
        Code = nameof(PasswordRequiresLower),
        Description = "A senha precisa ter pelo menos uma letra minúscula.",
    };

    public override IdentityError PasswordRequiresUpper() => new()
    {
        Code = nameof(PasswordRequiresUpper),
        Description = "A senha precisa ter pelo menos uma letra maiúscula.",
    };
}
