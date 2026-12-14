namespace Fecha11.Shared.Contracts.Media;

/// <summary>Limites de imagem compartilhados entre Media e quem recebe uploads (capa, foto de perfil).</summary>
public static class ImageLimits
{
    /// <summary>Tamanho máximo do arquivo enviado: 5 MB.</summary>
    public const int MaxBytes = 5 * 1024 * 1024;
}
