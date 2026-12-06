using Microsoft.AspNetCore.Identity;

namespace Fecha11.Modules.Identity.Domain;

/// <summary>
/// Usuário do ASP.NET Core Identity, com chave primária <see cref="Guid"/>
/// (não o <c>string</c> default do Identity).
///
/// <c>UserName</c> é sempre igual a <c>Email</c> ao criar o usuário (ver
/// <c>AuthController</c>): é isso que torna a unicidade de e-mail real no
/// índice único do banco (<c>NormalizedUserName</c>), já que
/// <c>NormalizedEmail</c> não ganha índice único por padrão no Identity
/// (ver ADR 0008 e o plano da spec 0002).
/// </summary>
public sealed class ApplicationUser : IdentityUser<Guid>;
