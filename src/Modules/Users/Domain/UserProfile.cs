namespace Fecha11.Modules.Users.Domain;

/// <summary>
/// Perfil do usuário (módulo Users). Demais campos de <c>.docs/DATA.md</c>
/// (foto, data de nascimento, telefone, endereço) ficam para a spec 0005, que
/// estende esta mesma tabela via migration própria.
///
/// <see cref="Id"/> é o mesmo <see cref="Guid"/> do <c>ApplicationUser</c>
/// (módulo Identity) — relação 1–1 por chave compartilhada, sem coluna
/// <c>UserId</c> separada. Este módulo não referencia <c>ApplicationUser</c>
/// (ADR 0003/0007): a integridade referencial (FK) real é declarada só pelo
/// host, em <c>Fecha11.Api/Infrastructure/CrossModuleRelationships.cs</c>
/// (ADR 0008).
/// </summary>
public sealed class UserProfile
{
    public Guid Id { get; set; }

    public required string FullName { get; set; }
}
