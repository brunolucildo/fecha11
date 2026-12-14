using System.Text;
using Fecha11.Modules.Media.Application;
using Fecha11.Shared.Contracts.Media;
using SkiaSharp;

namespace Fecha11.Api.Tests.Media;

/// <summary>
/// Spec 0015, Fatia 2 (R2/R8/R9): o sanitizador valida pelo conteúdo real, limita
/// dimensões e regrava em JPEG — o que remove o EXIF (inclusive GPS) e aplica a
/// orientação aos pixels. Sem banco: arquivos gerados em memória com SkiaSharp.
/// </summary>
public sealed class ImageSanitizerTests
{
    private readonly ImageSanitizer _sanitizer = new();

    private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format, int quality = 90)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, quality);
        return data.ToArray();
    }

    /// <summary>Imagem w×h com a metade esquerda vermelha e a direita azul.</summary>
    private static SKBitmap TwoToneBitmap(int w, int h, bool opaque = true)
    {
        var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, opaque ? SKAlphaType.Opaque : SKAlphaType.Premul));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Red);
        using var paint = new SKPaint { Color = SKColors.Blue };
        canvas.DrawRect(SKRect.Create(w / 2f, 0, w - w / 2f, h), paint);
        return bitmap;
    }

    /// <summary>Insere um segmento APP1/EXIF com a tag Orientation logo depois do SOI do JPEG.</summary>
    private static byte[] WithExifOrientation(byte[] jpeg, ushort orientation, string gpsMarker = "GPSLatitude-23.5505")
    {
        // TIFF big-endian: cabeçalho + 1 entrada (Orientation, SHORT) + texto de marcador de GPS.
        var tiff = new List<byte>
        {
            0x4D, 0x4D, 0x00, 0x2A, 0x00, 0x00, 0x00, 0x08,
            0x00, 0x01,
            0x01, 0x12, 0x00, 0x03, 0x00, 0x00, 0x00, 0x01, (byte)(orientation >> 8), (byte)orientation, 0x00, 0x00,
            0x00, 0x00, 0x00, 0x00,
        };
        tiff.AddRange(Encoding.ASCII.GetBytes(gpsMarker));

        var payload = new List<byte>(Encoding.ASCII.GetBytes("Exif\0\0"));
        payload.AddRange(tiff);
        var length = payload.Count + 2;

        var result = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE1, (byte)(length >> 8), (byte)length };
        result.AddRange(payload);
        result.AddRange(jpeg.Skip(2));
        return result.ToArray();
    }

    private static SKColor PixelAt(byte[] jpeg, int x, int y)
    {
        using var bitmap = SKBitmap.Decode(jpeg);
        return bitmap.GetPixel(x, y);
    }

    private static bool Contains(byte[] haystack, string text) =>
        haystack.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    [Theory]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public async Task Valid_images_become_jpeg(SKEncodedImageFormat format)
    {
        using var bitmap = TwoToneBitmap(80, 40);

        var result = await _sanitizer.SanitizeAsync(Encode(bitmap, format), CancellationToken.None);

        Assert.NotNull(result.Image);
        Assert.Equal("image/jpeg", result.Image!.ContentType);
        Assert.Equal((80, 40), (result.Image.Width, result.Image.Height));
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF }, result.Image.Content[..3]);
    }

    [Fact]
    public async Task Output_has_no_exif_even_when_the_input_carries_gps()
    {
        using var bitmap = TwoToneBitmap(80, 40);
        var input = WithExifOrientation(Encode(bitmap, SKEncodedImageFormat.Jpeg), orientation: 1);
        Assert.True(Contains(input, "Exif"), "sanidade: a entrada deveria ter EXIF");
        Assert.True(Contains(input, "GPSLatitude"), "sanidade: a entrada deveria ter o marcador de GPS");

        var result = await _sanitizer.SanitizeAsync(input, CancellationToken.None);

        var output = result.Image!.Content;
        Assert.False(Contains(output, "Exif"));
        Assert.False(Contains(output, "GPSLatitude"));
        // Nenhum segmento APP1 (FF E1) sobra no cabeçalho.
        for (var i = 0; i < output.Length - 1; i++)
        {
            Assert.False(output[i] == 0xFF && output[i + 1] == 0xE1, "APP1/EXIF não deveria existir na saída");
        }
    }

    [Fact]
    public async Task Exif_orientation_six_is_applied_to_the_pixels_before_the_metadata_is_dropped()
    {
        // 80×40 paisagem, esquerda vermelha / direita azul, orientação 6 (girar 90° horário):
        // exibida em pé (40×80) com o vermelho em cima e o azul embaixo.
        using var bitmap = TwoToneBitmap(80, 40);
        var input = WithExifOrientation(Encode(bitmap, SKEncodedImageFormat.Jpeg, 100), orientation: 6);

        var result = await _sanitizer.SanitizeAsync(input, CancellationToken.None);

        var image = result.Image!;
        Assert.Equal((40, 80), (image.Width, image.Height));
        var top = PixelAt(image.Content, 20, 10);
        var bottom = PixelAt(image.Content, 20, 70);
        Assert.True(top.Red > 180 && top.Blue < 90, $"topo deveria ser vermelho, foi {top}");
        Assert.True(bottom.Blue > 180 && bottom.Red < 90, $"base deveria ser azul, foi {bottom}");
    }

    [Fact]
    public async Task Large_images_are_reduced_to_1600_on_the_long_side()
    {
        using var bitmap = TwoToneBitmap(3200, 1600);

        var result = await _sanitizer.SanitizeAsync(Encode(bitmap, SKEncodedImageFormat.Jpeg, 70), CancellationToken.None);

        var image = result.Image!;
        Assert.Equal(1600, Math.Max(image.Width, image.Height));
        Assert.Equal(2, image.Width / image.Height);
    }

    [Fact]
    public async Task Transparent_png_is_flattened_on_white_not_black()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(40, 40, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Transparent);

        var result = await _sanitizer.SanitizeAsync(Encode(bitmap, SKEncodedImageFormat.Png), CancellationToken.None);

        var pixel = PixelAt(result.Image!.Content, 20, 20);
        Assert.True(pixel.Red > 240 && pixel.Green > 240 && pixel.Blue > 240, $"deveria ser branco, foi {pixel}");
    }

    [Theory]
    [InlineData("<svg xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"1\" height=\"1\"/></svg>")]
    [InlineData("isto é só texto, mesmo chamado de foto.jpg")]
    [InlineData("")]
    public async Task Non_image_content_is_an_unsupported_type(string text)
    {
        var result = await _sanitizer.SanitizeAsync(Encoding.UTF8.GetBytes(text), CancellationToken.None);

        Assert.Null(result.Image);
        Assert.Equal(ImageRejection.UnsupportedType, result.Rejection);
    }

    [Fact]
    public async Task Gif_is_an_unsupported_type()
    {
        // GIF mínimo (o Skia não codifica GIF): cabeçalho "GIF89a", 1×1, terminador.
        byte[] gif = [.. "GIF89a"u8, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x3B];

        var result = await _sanitizer.SanitizeAsync(gif, CancellationToken.None);

        Assert.Equal(ImageRejection.UnsupportedType, result.Rejection);
    }

    [Fact]
    public async Task Valid_signature_with_corrupted_body_is_an_invalid_image()
    {
        using var bitmap = TwoToneBitmap(80, 40);
        var bytes = Encode(bitmap, SKEncodedImageFormat.Png);
        var corrupted = bytes[..40].Concat(Enumerable.Repeat((byte)0x00, 64)).ToArray();

        var result = await _sanitizer.SanitizeAsync(corrupted, CancellationToken.None);

        Assert.Equal(ImageRejection.InvalidImage, result.Rejection);
    }

    [Fact]
    public async Task Truncated_header_only_jpeg_is_an_invalid_image()
    {
        var result = await _sanitizer.SanitizeAsync(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00 }, CancellationToken.None);

        Assert.Equal(ImageRejection.InvalidImage, result.Rejection);
    }

    [Fact]
    public async Task Content_above_five_megabytes_is_too_large_before_any_decoding()
    {
        var oversized = new byte[ImageSanitizer.MaxBytes + 1];
        oversized[0] = 0xFF;
        oversized[1] = 0xD8;
        oversized[2] = 0xFF;

        var result = await _sanitizer.SanitizeAsync(oversized, CancellationToken.None);

        Assert.Equal(ImageRejection.TooLarge, result.Rejection);
    }

    [Fact]
    public async Task Dimensions_above_the_limit_are_rejected_from_the_header_without_decoding()
    {
        // 9000×9000 de uma cor só: comprime muito (poucos KB) mas passa dos 8000 px / 16 MP.
        using var bitmap = new SKBitmap(new SKImageInfo(9000, 9000, SKColorType.Gray8, SKAlphaType.Opaque));
        bitmap.Erase(SKColors.White);
        var png = Encode(bitmap, SKEncodedImageFormat.Png);
        Assert.True(png.Length < ImageSanitizer.MaxBytes, "sanidade: o arquivo cabe nos 5 MB");

        var result = await _sanitizer.SanitizeAsync(png, CancellationToken.None);

        Assert.Equal(ImageRejection.InvalidImage, result.Rejection);
    }

    [Fact]
    public async Task Pixel_count_above_sixteen_megapixels_is_rejected_even_within_the_side_limit()
    {
        // 5000×4000 = 20 MP (lado ≤ 8000, mas acima de 16 MP).
        using var bitmap = new SKBitmap(new SKImageInfo(5000, 4000, SKColorType.Gray8, SKAlphaType.Opaque));
        bitmap.Erase(SKColors.White);
        var png = Encode(bitmap, SKEncodedImageFormat.Png);

        var result = await _sanitizer.SanitizeAsync(png, CancellationToken.None);

        Assert.Equal(ImageRejection.InvalidImage, result.Rejection);
    }

    [Fact]
    public async Task Concurrent_uploads_never_exceed_the_processing_gate()
    {
        using var bitmap = TwoToneBitmap(400, 300);
        var bytes = Encode(bitmap, SKEncodedImageFormat.Jpeg);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            _sanitizer.SanitizeAsync(bytes, CancellationToken.None)));

        Assert.All(results, r => Assert.NotNull(r.Image));
    }

    // ---- SanitizeSquareAsync (spec 0034, R3) ----

    private const int Side = 512;

    [Theory]
    [InlineData(1600, 900)]
    [InlineData(300, 300)]
    [InlineData(512, 512)]
    [InlineData(900, 1600)]
    [InlineData(8000, 1000)]
    public async Task Square_output_is_exactly_the_requested_side(int w, int h)
    {
        using var bitmap = TwoToneBitmap(w, h);

        var result = await _sanitizer.SanitizeSquareAsync(Encode(bitmap, SKEncodedImageFormat.Jpeg, 70), Side, CancellationToken.None);

        var image = result.Image!;
        Assert.Equal((Side, Side), (image.Width, image.Height));
        Assert.Equal("image/jpeg", image.ContentType);
        using var decoded = SKBitmap.Decode(image.Content);
        Assert.Equal((Side, Side), (decoded.Width, decoded.Height));
    }

    [Fact]
    public async Task Square_crops_the_center_not_a_corner()
    {
        // 300×100: vermelho | azul | vermelho em terços; o quadrado central (100×100) é só azul.
        using var bitmap = new SKBitmap(new SKImageInfo(300, 100, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Red);
            using var paint = new SKPaint { Color = SKColors.Blue };
            canvas.DrawRect(SKRect.Create(100, 0, 100, 100), paint);
        }

        var result = await _sanitizer.SanitizeSquareAsync(Encode(bitmap, SKEncodedImageFormat.Png), Side, CancellationToken.None);

        foreach (var (x, y) in new[] { (20, 20), (490, 20), (20, 490), (490, 490) })
        {
            var p = PixelAt(result.Image!.Content, x, y);
            Assert.True(p.Blue > 180 && p.Red < 90, $"({x},{y}) deveria ser azul, foi {p}");
        }
    }

    [Fact]
    public async Task Square_applies_exif_orientation_to_the_cropped_pixels()
    {
        // 160×80 armazenada (esquerda vermelha/direita azul) com orientação 6 (90° horário):
        // exibida em pé, vermelho em cima e azul embaixo.
        using var bitmap = TwoToneBitmap(160, 80);
        var input = WithExifOrientation(Encode(bitmap, SKEncodedImageFormat.Jpeg, 100), orientation: 6);

        var result = await _sanitizer.SanitizeSquareAsync(input, Side, CancellationToken.None);

        var content = result.Image!.Content;
        Assert.Equal((Side, Side), (result.Image.Width, result.Image.Height));
        foreach (var x in new[] { 20, 490 })
        {
            var top = PixelAt(content, x, 20);
            var bottom = PixelAt(content, x, 490);
            Assert.True(top.Red > 180 && top.Blue < 90, $"topo ({x}) deveria ser vermelho, foi {top}");
            Assert.True(bottom.Blue > 180 && bottom.Red < 90, $"base ({x}) deveria ser azul, foi {bottom}");
        }
    }

    [Fact]
    public async Task Square_output_has_no_exif_even_when_the_input_carries_gps()
    {
        using var bitmap = TwoToneBitmap(200, 100);
        var input = WithExifOrientation(Encode(bitmap, SKEncodedImageFormat.Jpeg), orientation: 1);
        Assert.True(Contains(input, "Exif") && Contains(input, "GPSLatitude"), "sanidade: a entrada deveria ter EXIF e GPS");

        var result = await _sanitizer.SanitizeSquareAsync(input, Side, CancellationToken.None);

        var output = result.Image!.Content;
        Assert.False(Contains(output, "Exif"));
        Assert.False(Contains(output, "GPSLatitude"));
        for (var i = 0; i < output.Length - 1; i++)
        {
            Assert.False(output[i] == 0xFF && output[i + 1] == 0xE1, "APP1/EXIF não deveria existir na saída");
        }
    }

    [Fact]
    public async Task Square_flattens_transparency_on_white()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(40, 40, SKColorType.Rgba8888, SKAlphaType.Premul));
        bitmap.Erase(SKColors.Transparent);

        var result = await _sanitizer.SanitizeSquareAsync(Encode(bitmap, SKEncodedImageFormat.Png), Side, CancellationToken.None);

        var pixel = PixelAt(result.Image!.Content, 256, 256);
        Assert.True(pixel.Red > 240 && pixel.Green > 240 && pixel.Blue > 240, $"deveria ser branco, foi {pixel}");
    }

    [Fact]
    public async Task Square_rejects_animated_gif_as_unsupported()
    {
        byte[] gif = [.. "GIF89a"u8, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x3B];

        var result = await _sanitizer.SanitizeSquareAsync(gif, Side, CancellationToken.None);

        Assert.Equal(ImageRejection.UnsupportedType, result.Rejection);
    }

    [Theory]
    [InlineData("")]
    [InlineData("isto é só texto")]
    public async Task Square_rejects_empty_and_non_image_content(string text)
    {
        var result = await _sanitizer.SanitizeSquareAsync(Encoding.UTF8.GetBytes(text), Side, CancellationToken.None);

        Assert.Equal(ImageRejection.UnsupportedType, result.Rejection);
    }

    [Fact]
    public async Task Square_rejects_corrupted_body_as_invalid_image()
    {
        using var bitmap = TwoToneBitmap(80, 40);
        var bytes = Encode(bitmap, SKEncodedImageFormat.Png);
        var corrupted = bytes[..40].Concat(Enumerable.Repeat((byte)0x00, 64)).ToArray();

        var result = await _sanitizer.SanitizeSquareAsync(corrupted, Side, CancellationToken.None);

        Assert.Equal(ImageRejection.InvalidImage, result.Rejection);
    }

    [Fact]
    public async Task Square_rejects_content_above_five_megabytes()
    {
        var oversized = new byte[ImageLimits.MaxBytes + 1];
        oversized[0] = 0xFF;
        oversized[1] = 0xD8;
        oversized[2] = 0xFF;

        var result = await _sanitizer.SanitizeSquareAsync(oversized, Side, CancellationToken.None);

        Assert.Equal(ImageRejection.TooLarge, result.Rejection);
    }

    [Fact]
    public async Task Square_rejects_dimensions_above_the_limit()
    {
        using var bitmap = new SKBitmap(new SKImageInfo(9000, 9000, SKColorType.Gray8, SKAlphaType.Opaque));
        bitmap.Erase(SKColors.White);

        var result = await _sanitizer.SanitizeSquareAsync(Encode(bitmap, SKEncodedImageFormat.Png), Side, CancellationToken.None);

        Assert.Equal(ImageRejection.InvalidImage, result.Rejection);
    }
}
