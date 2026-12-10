using System.Text;
using System.Text.RegularExpressions;

namespace CDRipper.Services;

/// <summary>Turns metadata text into a safe single Windows file or folder name.</summary>
public static partial class PathSafety
{
    public const int MaxLength = 120;
    private static readonly char[] Invalid = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    public static string Segment(string? value, string fallback = "Unknown")
    {
        var text = Clean(value);
        if (text.Length == 0) text = Clean(fallback);
        if (text.Length == 0) text = "Unknown";
        var stem = text.Split('.')[0].Trim();
        if (Reserved.Contains(stem)) text = "_" + text;
        return text;
    }

    private static string Clean(string? value)
    {
        var sb = new StringBuilder();
        foreach (var c in value ?? "") sb.Append(c < 32 || Array.IndexOf(Invalid, c) >= 0 ? '_' : c);
        var text = Whitespace().Replace(sb.ToString(), " ").Trim().TrimEnd('.', ' ');
        if (text.Length > MaxLength) text = text[..MaxLength].TrimEnd('.', ' ');
        return text;
    }
}
