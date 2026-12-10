using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CDRipper.Services;

public sealed record PreparedImage(byte[] Bytes, string MediaType)
{
    public string Base64 => Convert.ToBase64String(Bytes);
    public string DataUrl => $"data:{MediaType};base64,{Base64}";
}

/// <summary>
/// Resizes, auto-rotates and re-encodes photos before they are sent to an AI service.
/// Re-encoding without metadata strips EXIF data such as GPS location.
/// </summary>
public static class ImagePreparer
{
    public const int MaxLongEdge = 1600;
    private const int MaxPassthroughBytes = 15 * 1024 * 1024;
    private const string OrientationQuery = "/app1/ifd/{ushort=274}";

    public static PreparedImage Prepare(string path)
    {
        try
        {
            return Reencode(path);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not AiServiceException)
        {
            // Format Windows cannot decode (e.g. HEIC without the codec): send as-is if reasonably small.
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > MaxPassthroughBytes)
                throw new AiServiceException("This photo could not be resized and is too large to send. Save it as JPEG or PNG and try again.");
            return new PreparedImage(bytes, GuessMediaType(path));
        }
    }

    private static PreparedImage Reencode(string path)
    {
        BitmapFrame frame;
        using (var stream = File.OpenRead(path))
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            frame = decoder.Frames[0];
        }

        var longEdge = Math.Max(frame.PixelWidth, frame.PixelHeight);
        var scale = longEdge > MaxLongEdge ? MaxLongEdge / (double)longEdge : 1.0;
        var transform = new TransformGroup();
        transform.Children.Add(new ScaleTransform(scale, scale));
        var rotation = ReadRotation(frame);
        if (rotation != 0) transform.Children.Add(new RotateTransform(rotation));

        BitmapSource result = new TransformedBitmap(frame, transform);
        if (result.Format != PixelFormats.Bgr24 && result.Format != PixelFormats.Bgr32)
            result = new FormatConvertedBitmap(result, PixelFormats.Bgr24, null, 0);

        var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
        encoder.Frames.Add(BitmapFrame.Create(result));
        using var output = new MemoryStream();
        encoder.Save(output);
        return new PreparedImage(output.ToArray(), "image/jpeg");
    }

    private static double ReadRotation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata meta && meta.ContainsQuery(OrientationQuery) && meta.GetQuery(OrientationQuery) is ushort orientation)
                return orientation switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        }
        catch (Exception)
        {
            // Formats without EXIF support throw here; treat as upright.
        }
        return 0;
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
