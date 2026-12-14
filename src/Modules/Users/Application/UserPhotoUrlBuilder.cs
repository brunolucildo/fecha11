namespace Fecha11.Modules.Users.Application;

/// <summary>
/// Configuração do <see cref="UserPhotoUrlBuilder"/>. <see cref="PublicBaseUrl"/> é a base
/// pública de leitura do bucket (sem barra final); <c>null</c> = sem storage configurado,
/// ninguém tem URL de foto. O host sobrescreve o registro padrão (spec 0034), com a mesma
/// base usada pela capa da partida.
/// </summary>
public sealed record UserPhotoUrlOptions(string? PublicBaseUrl);

/// <summary>
/// Único ponto que monta a URL pública da foto de perfil (spec 0034, ADR 0037) a partir da
/// chave guardada em <c>UserProfile.PhotoKey</c>. A chave é <c>avatars/{guid}.jpg</c>, sem id
/// de usuário; sem chave (ou sem base configurada) a foto é <c>null</c>.
/// </summary>
public sealed class UserPhotoUrlBuilder(UserPhotoUrlOptions options)
{
    public string? Build(string? photoKey)
    {
        if (string.IsNullOrEmpty(photoKey) || string.IsNullOrEmpty(options.PublicBaseUrl))
        {
            return null;
        }

        return $"{options.PublicBaseUrl.TrimEnd('/')}/{photoKey}";
    }
}
