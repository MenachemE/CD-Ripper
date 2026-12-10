using System.IO;
using System.Net;
using System.Net.Http;
using CDRipper.Models;

namespace CDRipper.Services;

public sealed record AccurateRipTrackResult(int TrackNumber, uint CrcV1, uint CrcV2, int Confidence, bool Matched);

public sealed record AccurateRipResult(bool DiscFound, IReadOnlyList<AccurateRipTrackResult> Tracks, string Message);

/// <summary>
/// Verifies ripped tracks against the AccurateRip database (checksums submitted by other users of the same pressing).
/// Requires the correct drive read offset to match.
/// </summary>
public sealed class AccurateRipService
{
    private const int SamplesPerSector = 588;
    private const int WaveHeaderBytes = 44;
    private const int EdgeSkipSamples = SamplesPerSector * 5;

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("CDRipper/1.0");
        return client;
    }

    public async Task<AccurateRipResult> VerifyAsync(DiscInfo disc, IReadOnlyList<string> waveFiles, CancellationToken ct)
    {
        if (waveFiles.Count != disc.Tracks.Count)
            throw new ArgumentException("Every track must be ripped before AccurateRip verification.", nameof(waveFiles));

        var crcs = await Task.Run(() => waveFiles.Select((file, i) => ComputeTrackCrc(file, i == 0, i == waveFiles.Count - 1)).ToList(), ct);
        var (id1, id2, cddb) = ComputeDiscIds(disc);
        var url = WebAddress.Http($"www.accuraterip.com/accuraterip/{id1 & 0xF:x}/{(id1 >> 4) & 0xF:x}/{(id1 >> 8) & 0xF:x}/dBAR-{disc.Tracks.Count:000}-{id1:x8}-{id2:x8}-{cddb:x8}.bin");

        byte[]? database = null;
        try
        {
            using var response = await Http.GetAsync(url, ct);
            if (response.StatusCode != HttpStatusCode.NotFound)
            {
                response.EnsureSuccessStatusCode();
                database = await response.Content.ReadAsByteArrayAsync(ct);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            var unverified = crcs.Select((c, i) => new AccurateRipTrackResult(disc.Tracks[i].Number, c.V1, c.V2, 0, false)).ToList();
            return new AccurateRipResult(false, unverified, "AccurateRip could not be reached, so the rip was not cross-checked.");
        }

        IReadOnlyList<(int[] Confidence, uint[] Crc)> pressings = database is null
            ? Array.Empty<(int[] Confidence, uint[] Crc)>()
            : Parse(database, disc.Tracks.Count);
        var results = new List<AccurateRipTrackResult>();
        for (var i = 0; i < crcs.Count; i++)
        {
            var (v1, v2) = crcs[i];
            var confidence = 0;
            var matched = false;
            foreach (var pressing in pressings)
            {
                if (pressing.Crc[i] != v1 && pressing.Crc[i] != v2) continue;
                matched = true;
                confidence = Math.Max(confidence, pressing.Confidence[i]);
            }
            results.Add(new AccurateRipTrackResult(disc.Tracks[i].Number, v1, v2, confidence, matched));
        }

        var found = pressings.Count > 0;
        var matchedCount = results.Count(r => r.Matched);
        var message = !found
            ? "This disc is not in the AccurateRip database yet, so the rip could not be cross-checked."
            : matchedCount == results.Count
                ? $"All {results.Count} tracks were accurately ripped (verified with AccurateRip)."
                : $"{matchedCount} of {results.Count} tracks matched AccurateRip. Check the drive read offset in Settings, or clean the disc and re-rip.";
        return new AccurateRipResult(found, results, message);
    }

    public static (uint Id1, uint Id2, uint CddbId) ComputeDiscIds(DiscInfo disc)
    {
        uint id1 = 0, id2 = 0;
        for (var i = 0; i < disc.Tracks.Count; i++)
        {
            var offset = (uint)Math.Max(0, disc.Tracks[i].StartLba);
            id1 += offset;
            id2 += Math.Max(offset, 1u) * (uint)(i + 1);
        }
        var leadOut = (uint)Math.Max(0, disc.LeadOutLba);
        id1 += leadOut;
        id2 += leadOut * (uint)(disc.Tracks.Count + 1);
        return (id1, id2, ComputeCddbId(disc));
    }

    public static uint ComputeCddbId(DiscInfo disc)
    {
        static int DigitSum(int value)
        {
            var sum = 0;
            while (value > 0) { sum += value % 10; value /= 10; }
            return sum;
        }
        if (disc.Tracks.Count == 0) return 0;
        var n = disc.Tracks.Sum(t => DigitSum((t.StartLba + 150) / 75));
        var total = (disc.LeadOutLba + 150) / 75 - (disc.Tracks[0].StartLba + 150) / 75;
        return ((uint)(n % 0xFF) << 24) | ((uint)total << 8) | (uint)disc.Tracks.Count;
    }

    /// <summary>AccurateRip v1 and v2 checksums of a 16-bit stereo WAV written by CdDriveService.</summary>
    public static (uint V1, uint V2) ComputeTrackCrc(string wavePath, bool isFirstTrack, bool isLastTrack)
    {
        using var stream = new FileStream(wavePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        stream.Seek(WaveHeaderBytes, SeekOrigin.Begin);
        var totalSamples = (stream.Length - WaveHeaderBytes) / 4;
        long checkFrom = isFirstTrack ? EdgeSkipSamples : 0;
        var checkTo = isLastTrack ? totalSamples - EdgeSkipSamples : totalSamples;

        uint v1 = 0, v2 = 0;
        long position = 1;
        var buffer = new byte[SamplesPerSector * 4 * 64];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            for (var i = 0; i + 3 < read; i += 4, position++)
            {
                if (position < checkFrom || position > checkTo) continue;
                var sample = BitConverter.ToUInt32(buffer, i);
                unchecked
                {
                    v1 += sample * (uint)position;
                    var product = (ulong)sample * (ulong)position;
                    v2 += (uint)product + (uint)(product >> 32);
                }
            }
        }
        return (v1, v2);
    }

    /// <summary>Parses a dBAR file: one block per known pressing, each with per-track confidence and CRC.</summary>
    public static IReadOnlyList<(int[] Confidence, uint[] Crc)> Parse(byte[] data, int trackCount)
    {
        var pressings = new List<(int[] Confidence, uint[] Crc)>();
        var offset = 0;
        while (offset + 13 <= data.Length)
        {
            int count = data[offset];
            offset += 13;
            if (offset + count * 9 > data.Length) break;
            var confidence = new int[count];
            var crc = new uint[count];
            for (var t = 0; t < count; t++)
            {
                confidence[t] = data[offset];
                crc[t] = BitConverter.ToUInt32(data, offset + 1);
                offset += 9;
            }
            if (count == trackCount) pressings.Add((confidence, crc));
        }
        return pressings;
    }
}
