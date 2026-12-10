using Windows.Graphics.Imaging;

namespace CDRipper.Services;

public readonly record struct RgbColor(byte R, byte G, byte B);

/// <summary>Picks a usable accent colour from cover art (favouring saturated colours over greys).</summary>
public static class CoverPalette
{
    public static async Task<RgbColor?> GetAccentAsync(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            using var stream = file.AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            var transform = new BitmapTransform { ScaledWidth = 32, ScaledHeight = 32, InterpolationMode = BitmapInterpolationMode.Linear };
            var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, transform,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb);
            return FromBgra(data.DetachPixelData());
        }
        catch
        {
            return null;
        }
    }

    public static RgbColor FromBgra(ReadOnlySpan<byte> bgra)
    {
        double r = 0, g = 0, b = 0, total = 0;
        for (var i = 0; i + 3 < bgra.Length; i += 4)
        {
            double pb = bgra[i] / 255d, pg = bgra[i + 1] / 255d, pr = bgra[i + 2] / 255d;
            var max = Math.Max(pr, Math.Max(pg, pb));
            var min = Math.Min(pr, Math.Min(pg, pb));
            var saturation = max <= 0 ? 0 : (max - min) / max;
            var midtone = 1 - Math.Abs(max - 0.6);
            var weight = saturation * saturation * midtone + 0.01;
            r += pr * weight; g += pg * weight; b += pb * weight; total += weight;
        }
        if (total <= 0) return new RgbColor(96, 96, 112);
        return Normalize(r / total, g / total, b / total);
    }

    /// <summary>Clamp lightness so the colour works as a background tint in light and dark themes.</summary>
    private static RgbColor Normalize(double r, double g, double b)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var lightness = (max + min) / 2;
        var target = Math.Clamp(lightness, 0.35, 0.6);
        var shift = target - lightness;
        static byte C(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return new RgbColor(C(r + shift), C(g + shift), C(b + shift));
    }
}
