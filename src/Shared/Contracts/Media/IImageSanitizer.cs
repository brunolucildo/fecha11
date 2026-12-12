namespace Fecha11.Shared.Contracts.Media;

/// <summary>Por que uma imagem foi recusada (spec 0015, R2/R9).</summary>
public enum ImageRejection
{
    /// <summary>Não é JPEG, PNG nem WebP estático (inclui SVG, GIF, WebP animado, texto).</summary>
    UnsupportedType,

    /// <summary>Maior que o limite de bytes (5 MB).</summary>
    TooLarge,

    /// <summary>Tem assinatura válida, mas está corrompida ou excede os limites de dimensão.</summary>
    InvalidImage,
}

/// <summary>Imagem regravada: sem metadados (EXIF), orientação aplicada, lado maior limitado.</summary>
public sealed record SanitizedImage(byte[] Content, string ContentType, int Width, int Height);

/// <summary>Resultado de <see cref="IImageSanitizer.SanitizeAsync"/>: ou a imagem, ou o motivo da recusa.</summary>
public sealed record ImageSanitizeResult(SanitizedImage? Image, ImageRejection? Rejection)
{
    public static ImageSanitizeResult Ok(SanitizedImage image) => new(image, null);

    public static ImageSanitizeResult Rejected(ImageRejection rejection) => new(null, rejection);
}

/// <summary>
/// Valida pelo conteúdo real (assinatura + decodificação), limita dimensões e
/// <b>regrava</b> a imagem em JPEG — o que remove EXIF/GPS (spec 0015, R8/R9).
/// Contrato em <c>/Shared</c> (ADR 0003); implementado por Media.
/// </summary>
public interface IImageSanitizer
{
    Task<ImageSanitizeResult> SanitizeAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken);
}
