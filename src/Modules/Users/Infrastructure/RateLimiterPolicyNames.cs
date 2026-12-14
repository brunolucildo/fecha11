namespace Fecha11.Modules.Users.Infrastructure;

/// <summary>
/// Nomes das policies de rate limiting usadas pelos endpoints do módulo Users. Classe própria
/// do módulo (não reaproveita a de Matches nem a de Identity: ADR 0003/0007); o nome da classe
/// é igual por convenção.
/// </summary>
public static class RateLimiterPolicyNames
{
    /// <summary>
    /// Janela fixa por usuário autenticado (IP como fallback), limite configurável
    /// (<c>RateLimiting:ProfilePhotoUploads:PermitLimit</c>, padrão 10/min): envio e remoção
    /// da foto de perfil (spec 0034) processam imagem e escrevem no storage, com orçamento
    /// próprio, separado do de capa.
    /// </summary>
    public const string ProfilePhotoUploads = "ProfilePhotoUploads";
}
