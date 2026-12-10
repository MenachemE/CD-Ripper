using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace CDRipper.Services;

public sealed record PreparedImage(byte[] Bytes, string MediaType)
{
    public string Base64 => Convert.ToBase64String(Bytes);
    public string DataUrl => $"data:{MediaType};base64,{Base64}";
}

/// <summary>
/// Resizes, auto-rotates and re-encodes photos before they are sent to an AI service.
/// Re-encoding without metadata strips EXIF data such as GPS location.
/// Uses Windows' built-in imaging (WIC), so HEIC works when the HEIF extension is installed.
/// </summary>
public static class ImagePreparer
{
    public const int MaxLongEdge = 1600;
    private const int MaxPassthroughBytes = 15 * 1024 * 1024;

    public static async Task<PreparedImage> PrepareAsync(string path, CancellationToken ct = default)
    {
        try
        {
            return await ReencodeAsync(path, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AiServiceException)
        {
            // Format Windows cannot decode: send as-is if reasonably small.
            var bytes = await File.ReadAllBytesAsync(path, ct);
            if (bytes.Length > MaxPassthroughBytes)
                throw new AiServiceException("This photo could not be resized and is too large to send. Save it as JPEG or PNG and try again.");
            return new PreparedImage(bytes, GuessMediaType(path));
        }
    }

    private static async Task<PreparedImage> ReencodeAsync(string path, CancellationToken ct)
    {
        using var file = File.OpenRead(path);
        using var input = file.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(input);
        ct.ThrowIfCancellationRequested();

        var longEdge = Math.Max(decoder.PixelWidth, decoder.PixelHeight);
        var scale = longEdge > MaxLongEdge ? MaxLongEdge / (double)longEdge : 1.0;
        var scaledWidth = (uint)Math.Max(1, Math.Round(decoder.PixelWidth * scale));
        var scaledHeight = (uint)Math.Max(1, Math.Round(decoder.PixelHeight * scale));
        var transform = new BitmapTransform
        {
            ScaledWidth = scaledWidth,
            ScaledHeight = scaledHeight,
            InterpolationMode = BitmapInterpolationMode.Fant,
        };
        var pixels = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
        ct.ThrowIfCancellationRequested();

        // EXIF rotation by 90/270 degrees swaps the output dimensions.
        var rotated = decoder.OrientedPixelWidth != decoder.PixelWidth;
        var outWidth = rotated ? scaledHeight : scaledWidth;
        var outHeight = rotated ? scaledWidth : scaledHeight;

        using var output = new InMemoryRandomAccessStream();
        var options = new BitmapPropertySet { { "ImageQuality", new BitmapTypedValue(0.85f, PropertyType.Single) } };
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output, options);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, outWidth, outHeight, 96, 96, pixels.DetachPixelData());
        await encoder.FlushAsync();

        var bytes = new byte[output.Size];
        using (var reader = new DataReader(output.GetInputStreamAt(0)))
        {
            await reader.LoadAsync((uint)output.Size);
            reader.ReadBytes(bytes);
        }
        return new PreparedImage(bytes, "image/jpeg");
    }

    private static string GuessMediaType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        ".heic" or ".heif" => "image/heic",
        _ => "image/jpeg",
    };
}
