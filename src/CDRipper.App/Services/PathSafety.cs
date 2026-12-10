using System.Text;
using System.IO;

namespace CDRipper.Services;

public static class PathSafety
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    { "CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9","LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9" };
    public static string Segment(string? value, string fallback="Unknown")
    {
        var source = string.IsNullOrWhiteSpace(value) ? fallback : value.Trim(); var invalid = Path.GetInvalidFileNameChars(); var b = new StringBuilder(source.Length);
        foreach (var c in source.Normalize(NormalizationForm.FormKC)) b.Append(invalid.Contains(c) || char.IsControl(c) ? '_' : c);
        var result = b.ToString().Trim().TrimEnd('.', ' ');
        if (string.IsNullOrWhiteSpace(result)) result = fallback;
        if (Reserved.Contains(result)) result = "_" + result;
        return result.Length > 120 ? result[..120].TrimEnd() : result;
    }
}
