using Fecha11.Shared.Contracts.Media;
using SkiaSharp;

namespace Fecha11.Modules.Media.Application;

/// <summary>
/// Valida e regrava imagens (spec 0015, R2/R8/R9; plano D3/D4). Aceita só
/// JPEG, PNG e WebP **estático**, reconhecidos pela assinatura dos bytes (nunca
/// pela extensão nem pelo <c>Content-Type</c>); recusa SVG, GIF, WebP animado e
/// texto. Limites verificados no cabeçalho <b>antes</b> de decodificar (anti
/// bomba de descompressão): lado até 8000 px e 16 megapixels; a decodificação já
/// sai reduzida. A saída é sempre JPEG (qualidade 85, lado maior até 1600 px,
/// fundo branco sob transparência), com a orientação EXIF aplicada aos pixels —
/// regravar descarta todo o EXIF (inclusive GPS). No máximo 2 imagens são
/// processadas ao mesmo tempo (o Render free tem 512 MB).
/// </summary>
public sealed class ImageSanitizer : IImageSanitizer
{
    public const int MaxBytes = ImageLimits.MaxBytes;
    public const int MaxInputSide = 8000;
    public const int MaxInputPixels = 16_000_000;
    public const int MaxOutputSide = 1600;
    public const int JpegQuality = 85;
    public const string OutputContentType = "image/jpeg";

    private static readonly SemaphoreSlim Gate = new(2, 2);

    public Task<ImageSanitizeResult> SanitizeAsync(ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
        RunAsync(content, 0, cancellationToken);

    public Task<ImageSanitizeResult> SanitizeSquareAsync(ReadOnlyMemory<byte> content, int side, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(side, 0);
        return RunAsync(content, side, cancellationToken);
    }

    // squareSide == 0: modo capa (lado maior até 1600); > 0: quadrado central side×side.
    private static async Task<ImageSanitizeResult> RunAsync(ReadOnlyMemory<byte> content, int squareSide, CancellationToken cancellationToken)
    {
        if (content.Length > MaxBytes)
        {
            return ImageSanitizeResult.Rejected(ImageRejection.TooLarge);
        }

        if (!HasSupportedSignature(content.Span))
        {
            return ImageSanitizeResult.Rejected(ImageRejection.UnsupportedType);
        }

        await Gate.WaitAsync(cancellationToken);
        try
        {
            return Sanitize(content.Span, squareSide);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static ImageSanitizeResult Sanitize(ReadOnlySpan<byte> content, int squareSide)
    {
        try
        {
            using var data = SKData.CreateCopy(content);
            using var codec = SKCodec.Create(data);
            if (codec is null)
            {
                return ImageSanitizeResult.Rejected(ImageRejection.InvalidImage);
            }

            var info = codec.Info;
            if (info.Width <= 0
                || info.Height <= 0
                || info.Width > MaxInputSide
                || info.Height > MaxInputSide
                || (long)info.Width * info.Height > MaxInputPixels)
            {
                return ImageSanitizeResult.Rejected(ImageRejection.InvalidImage);
            }

            if (codec.FrameCount > 1)
            {
                return ImageSanitizeResult.Rejected(ImageRejection.UnsupportedType);
            }

            // Quadrado: decodifica reduzido só pelo MENOR lado (com folga de 2x); nunca pelo maior.
            var scale = squareSide > 0
                ? Math.Min(1f, 2f * squareSide / Math.Min(info.Width, info.Height))
                : Math.Min(1f, MaxOutputSide / (float)Math.Max(info.Width, info.Height));
            var scaled = codec.GetScaledDimensions(scale);
            var decodeInfo = new SKImageInfo(
                Math.Max(1, scaled.Width), Math.Max(1, scaled.Height), SKColorType.Rgba8888, SKAlphaType.Premul);

            using var bitmap = new SKBitmap(decodeInfo);
            var status = codec.GetPixels(decodeInfo, bitmap.GetPixels());
            if (status is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            {
                return ImageSanitizeResult.Rejected(ImageRejection.InvalidImage);
            }

            return squareSide > 0
                ? RenderSquare(bitmap, codec.EncodedOrigin, squareSide)
                : Render(bitmap, codec.EncodedOrigin);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ImageSanitizeResult.Rejected(ImageRejection.InvalidImage);
        }
    }

    private static ImageSanitizeResult Render(SKBitmap bitmap, SKEncodedOrigin origin)
    {
        var fit = Math.Min(1f, MaxOutputSide / (float)Math.Max(bitmap.Width, bitmap.Height));
        var drawWidth = Math.Max(1, (int)Math.Round(bitmap.Width * fit));
        var drawHeight = Math.Max(1, (int)Math.Round(bitmap.Height * fit));

        var swaps = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var outWidth = swaps ? drawHeight : drawWidth;
        var outHeight = swaps ? drawWidth : drawHeight;

        using var surface = SKSurface.Create(
            new SKImageInfo(outWidth, outHeight, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.SetMatrix(OrientationMatrix(origin, drawWidth, drawHeight));

        using var image = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(
            image,
            SKRect.Create(drawWidth, drawHeight),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        if (encoded is null)
        {
            return ImageSanitizeResult.Rejected(ImageRejection.InvalidImage);
        }

        return ImageSanitizeResult.Ok(
            new SanitizedImage(encoded.ToArray(), OutputContentType, outWidth, outHeight));
    }

    private static ImageSanitizeResult RenderSquare(SKBitmap bitmap, SKEncodedOrigin origin, int side)
    {
        // O quadrado central da imagem armazenada é o quadrado central da imagem orientada
        // (a rotação/espelho mantém o centro e o formato quadrado), então recorta antes.
        var crop = Math.Min(bitmap.Width, bitmap.Height);
        var source = SKRect.Create((bitmap.Width - crop) / 2f, (bitmap.Height - crop) / 2f, crop, crop);

        using var surface = SKSurface.Create(
            new SKImageInfo(side, side, SKColorType.Rgba8888, SKAlphaType.Opaque));
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.SetMatrix(OrientationMatrix(origin, side, side));

        using var image = SKImage.FromBitmap(bitmap);
        canvas.DrawImage(
            image,
            source,
            SKRect.Create(side, side),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));

        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Jpeg, JpegQuality);
        if (encoded is null)
        {
            return ImageSanitizeResult.Rejected(ImageRejection.InvalidImage);
        }

        return ImageSanitizeResult.Ok(new SanitizedImage(encoded.ToArray(), OutputContentType, side, side));
    }

    /// <summary>Matriz que leva uma imagem w×h (já na escala de saída) para a orientação correta.</summary>
    private static SKMatrix OrientationMatrix(SKEncodedOrigin origin, float w, float h) => origin switch
    {
        SKEncodedOrigin.TopRight => Make(-1, 0, w, 0, 1, 0),
        SKEncodedOrigin.BottomRight => Make(-1, 0, w, 0, -1, h),
        SKEncodedOrigin.BottomLeft => Make(1, 0, 0, 0, -1, h),
        SKEncodedOrigin.LeftTop => Make(0, 1, 0, 1, 0, 0),
        SKEncodedOrigin.RightTop => Make(0, -1, h, 1, 0, 0),
        SKEncodedOrigin.RightBottom => Make(0, -1, h, -1, 0, w),
        SKEncodedOrigin.LeftBottom => Make(0, 1, 0, -1, 0, w),
        _ => SKMatrix.Identity,
    };

    // x' = scaleX*x + skewX*y + transX ; y' = skewY*x + scaleY*y + transY
    private static SKMatrix Make(float scaleX, float skewX, float transX, float skewY, float scaleY, float transY) =>
        new(scaleX, skewX, transX, skewY, scaleY, transY, 0, 0, 1);

    private static bool HasSupportedSignature(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return true;
        }

        ReadOnlySpan<byte> png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (bytes.Length >= png.Length && bytes[..png.Length].SequenceEqual(png))
        {
            return true;
        }

        // WebP: "RIFF" <tamanho> "WEBP"
        return bytes.Length >= 12
            && bytes[..4].SequenceEqual("RIFF"u8)
            && bytes.Slice(8, 4).SequenceEqual("WEBP"u8);
    }
}
