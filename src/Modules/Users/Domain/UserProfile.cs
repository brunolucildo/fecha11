namespace Fecha11.Modules.Users.Domain;

/// <summary>
/// Perfil do usuário (módulo Users). Campos pessoais expandidos pela spec
/// 0005 (fatia 1 — "Perfil"): foto (chave do objeto no storage, spec 0034),
/// data de nascimento, telefone,
/// endereço. Todos os campos novos são anuláveis de propósito (facilita a
/// futura anonimização de conta, P1/P2, sem exigir migration nova —
/// `.specs/0005-user-profile-preferences.md`, seção "Riscos e dependências").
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

    /// <summary>
    /// Chave do objeto da foto de perfil no storage (<c>avatars/{guid}.jpg</c>, sem id de
    /// usuário; spec 0034, ADR 0037) ou <c>null</c> (sem foto). Nunca aceita por nenhum
    /// request DTO: só os endpoints <c>PUT/DELETE /me/profile/photo</c> a alteram. A URL
    /// pública é montada na leitura por <c>UserPhotoUrlBuilder</c>.
    /// </summary>
    public string? PhotoKey { get; set; }

    /// <summary>
    /// Data de nascimento (opcional). Validada no caso de uso: não pode estar
    /// no futuro (comparado no fuso <c>America/Sao_Paulo</c>) nem anterior a
    /// 1900.
    /// </summary>
    public DateOnly? BirthDate { get; set; }

    /// <summary>Normalizado e gravado só com dígitos (DDD + número, 10–11 dígitos).</summary>
    public string? Phone { get; set; }

    public string? AddressStreet { get; set; }

    public string? AddressCity { get; set; }

    /// <summary>UF, validada contra a lista fechada das 27 (26 estados + DF).</summary>
    public string? AddressState { get; set; }

    /// <summary>CEP, normalizado e gravado só com 8 dígitos.</summary>
    public string? AddressZipCode { get; set; }
}
