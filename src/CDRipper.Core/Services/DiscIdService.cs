using System.Security.Cryptography;
using System.Text;
using CDRipper.Models;

namespace CDRipper.Services;

/// <summary>Computes the MusicBrainz disc ID and TOC string from a disc's table of contents.</summary>
public static class DiscIdService
{
    private const int LeadIn = 150;

    public static string Calculate(byte first, byte last, int leadOutLba, IReadOnlyList<DiscTrack> tracks)
    {
        var sb = new StringBuilder(4 + 100 * 8);
        sb.Append(first.ToString("X2"));
        sb.Append(last.ToString("X2"));
        var offsets = new int[100];
        offsets[0] = leadOutLba + LeadIn;
        foreach (var track in tracks)
            if (track.Number is >= 1 and <= 99) offsets[track.Number] = track.StartLba + LeadIn;
        foreach (var offset in offsets) sb.Append(offset.ToString("X8"));
#pragma warning disable CA5350 // SHA-1 is mandated by the MusicBrainz disc ID specification.
        var hash = SHA1.HashData(Encoding.ASCII.GetBytes(sb.ToString()));
#pragma warning restore CA5350
        return Convert.ToBase64String(hash).Replace('+', '.').Replace('/', '_').Replace('=', '-');
    }

    /// <summary>TOC in the MusicBrainz "toc" parameter format: first+last+leadout+offset1+...</summary>
    public static string BuildToc(DiscInfo disc)
    {
        var parts = new List<int> { disc.FirstTrack, disc.LastTrack, disc.LeadOutLba + LeadIn };
        parts.AddRange(disc.Tracks.Select(t => t.StartLba + LeadIn));
        return string.Join('+', parts);
    }
}
