using CDRipper.Models;

namespace CDRipper.Services;

public sealed record OffsetDetectionResult(bool Found, int Offset, int Confidence, string DriveModel, string Message);

/// <summary>
/// Finds the drive's read offset the way EAC and XLD do: read one track with a margin on both sides,
/// then slide the window sample by sample until its AccurateRip checksum matches the database.
/// Needs a disc that is in AccurateRip (most popular CDs are) with at least three tracks.
/// </summary>
public sealed class DriveOffsetDetector
{
    public const int MaxOffset = 3000;
    private const int MarginSectors = 6; // 6 × 588 = 3528 samples, more than MaxOffset

    private readonly CdDriveService _drive;

    public DriveOffsetDetector(CdDriveService? drive = null) => _drive = drive ?? new CdDriveService();

    public async Task<OffsetDetectionResult> DetectAsync(DiscInfo disc, IProgress<string>? progress, CancellationToken ct)
    {
        var model = string.IsNullOrWhiteSpace(disc.DriveModel) ? _drive.GetDriveModel(disc.DriveLetter) : disc.DriveModel;
        if (disc.Tracks.Count < 3)
            return new(false, 0, 0, model, "Offset detection needs a CD with at least three tracks. Try a different, popular album.");

        progress?.Report("Looking the disc up in AccurateRip…");
        IReadOnlyList<AccurateRipPressing> pressings;
        try
        {
            pressings = await AccurateRipService.DownloadAsync(disc, ct);
        }
        catch (HttpRequestException)
        {
            return new(false, 0, 0, model, "AccurateRip could not be reached. Check your internet connection.");
        }
        if (pressings.Count == 0)
            return new(false, 0, 0, model, "This disc is not in AccurateRip. Try a popular, mass-market album.");

        // Try up to two middle tracks (first/last tracks have special edge rules), shortest first for speed.
        var candidates = Enumerable.Range(1, disc.Tracks.Count - 2).OrderBy(i => disc.Tracks[i].SectorCount).Take(2);
        foreach (var index in candidates)
        {
            var track = disc.Tracks[index];
            progress?.Report($"Reading track {track.Number:00} to measure the offset…");
            var start = track.StartLba - MarginSectors;
            var sectors = track.SectorCount + 2 * MarginSectors;
            var raw = await Task.Run(() => _drive.ReadRawRange(disc.DriveLetter, start, sectors, disc.LeadOutLba, ct), ct);

            var expected = pressings.Select(p => (p.Crc[index], p.Confidence[index])).Where(e => e.Item1 != 0).ToList();
            var match = FindOffset(ToSamples(raw), MarginSectors * AccurateRipService.SamplesPerSector, track.SectorCount * AccurateRipService.SamplesPerSector, MaxOffset, expected);
            if (match is { } m)
                return new(true, m.Offset, m.Confidence, model,
                    $"Read offset {m.Offset:+0;-0;0} samples (matched {m.Confidence} other rips on track {track.Number:00}).");
        }
        return new(false, 0, 0, model, "No offset between -3000 and +3000 matched AccurateRip. The disc may be a different pressing; try another popular CD.");
    }

    internal static uint[] ToSamples(byte[] raw)
    {
        var samples = new uint[raw.Length / 4];
        Buffer.BlockCopy(raw, 0, samples, 0, samples.Length * 4);
        return samples;
    }

    /// <summary>
    /// Slides an N-sample window across the buffer and returns the offset whose AccurateRip v1 checksum
    /// (Σ sample × position) matches an expected checksum. Updates the checksum in O(1) per step:
    /// W' = W − S + x[b+N]·N and S' = S − x[b] + x[b+N], all modulo 2³².
    /// </summary>
    internal static (int Offset, int Confidence)? FindOffset(uint[] samples, int marginSamples, int trackSamples, int maxOffset, IReadOnlyList<(uint Crc, int Confidence)> expected)
    {
        if (expected.Count == 0) return null;
        var lowest = Math.Max(-maxOffset, -marginSamples);
        var highest = Math.Min(maxOffset, samples.Length - marginSamples - trackSamples);
        if (highest < lowest) return null;

        var begin = marginSamples + lowest;
        uint weighted = 0, sum = 0;
        unchecked
        {
            for (var k = 0; k < trackSamples; k++)
            {
                weighted += samples[begin + k] * (uint)(k + 1);
                sum += samples[begin + k];
            }
        }

        (int Offset, int Confidence)? best = null;
        for (var offset = lowest; ; offset++)
        {
            foreach (var (crc, confidence) in expected)
                if (crc == weighted && (best is null || confidence > best.Value.Confidence))
                    best = (offset, confidence);
            if (offset == highest) break;

            var b = marginSamples + offset;
            unchecked
            {
                var incoming = samples[b + trackSamples];
                weighted = weighted - sum + incoming * (uint)trackSamples;
                sum = sum - samples[b] + incoming;
            }
        }
        return best;
    }
}
