using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using CDRipper.Models;

namespace CDRipper.Services;

public sealed record RipOptions(int ReadOffsetSamples, bool SecureMode);

public sealed class RipStats
{
    public Dictionary<int, int> SuspectSectorsByTrack { get; } = [];
    public int RereadBlocks { get; set; }
    public int TotalSuspectSectors => SuspectSectorsByTrack.Values.Sum();
}

public sealed record RipOutput(IReadOnlyList<string> Files, RipStats Stats);

public sealed class CdDriveService
{
    private const uint IoctlCdromReadToc = 0x00024000, IoctlCdromRawRead = 0x0002403E;
    private const uint GenericRead = 0x80000000, ShareRead = 1, ShareWrite = 2, OpenExisting = 3;
    private const int RawSectorSize = 2352, CookedSectorSize = 2048, CddaTrackMode = 2, BytesPerSample = 4;
    private const int DataTrackControlBit = 0x04;
    /// <summary>Gap between the audio session and the data session on an Enhanced CD (lead-out + lead-in + pregap).</summary>
    private const int EnhancedCdSessionGap = 11400;
    private const int SectorsPerRead = 20;
    private const int CacheBustSectors = 20;
    private const int MaxSecureRereads = 14;
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

    public IReadOnlyList<string> GetDrives() => DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.CDRom).Select(x => x.Name[..2].ToUpperInvariant()).Order().ToArray();

    public DiscInfo ReadDisc(string drive)
    {
        using var handle = Open(drive);
        var toc = new byte[804];
        if (!DeviceIoControl(handle, IoctlCdromReadToc, null, 0, toc, toc.Length, out var returned, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read the CD table of contents. Insert an audio CD and close other disc software.");
        if (returned < 20) throw new InvalidDataException("The drive returned an incomplete CD table of contents.");

        var first = toc[2];
        var last = toc[3];
        if (last < first) throw new InvalidDataException("This disc has no tracks.");

        var entries = new List<(int Number, int Control, int Lba)>();
        var count = Math.Min(last - first + 2, (returned - 4) / 8);
        for (var i = 0; i < count; i++)
        {
            var o = 4 + i * 8;
            var control = toc[o + 1] & 0x0F;
            var number = toc[o + 2];
            var lba = ((toc[o + 5] * 60 + toc[o + 6]) * 75 + toc[o + 7]) - 150;
            entries.Add((number, control, lba));
        }

        var leadOut = entries.FirstOrDefault(x => x.Number == 0xAA).Lba;
        if (leadOut <= 0 && entries.Count > last - first + 1) leadOut = entries[^1].Lba;

        var trackEntries = entries.Where(x => x.Number >= first && x.Number <= last).OrderBy(x => x.Number).ToList();
        if (trackEntries.Count != last - first + 1) throw new InvalidDataException("The drive returned an incomplete CD table of contents.");

        static bool IsData((int Number, int Control, int Lba) e) => (e.Control & DataTrackControlBit) != 0;
        if (trackEntries.All(IsData)) throw new InvalidDataException("This is a data disc, not an audio CD.");
        if (IsData(trackEntries[0])) throw new NotSupportedException("Mixed-mode discs (data track first) are not supported yet.");

        var audioEntries = trackEntries.TakeWhile(e => !IsData(e)).ToList();
        if (trackEntries.Skip(audioEntries.Count).Any(e => !IsData(e)))
            throw new NotSupportedException("This disc has audio tracks after a data track, which is not supported yet.");
        var audioLeadOut = audioEntries.Count < trackEntries.Count ? trackEntries[audioEntries.Count].Lba - EnhancedCdSessionGap : leadOut;

        var tracks = new List<DiscTrack>();
        for (var i = 0; i < audioEntries.Count; i++)
        {
            var start = audioEntries[i].Lba;
            var end = i == audioEntries.Count - 1 ? audioLeadOut : audioEntries[i + 1].Lba;
            if (end <= start) throw new InvalidDataException($"Invalid track boundary for track {audioEntries[i].Number}.");
            tracks.Add(new DiscTrack { Number = audioEntries[i].Number, StartLba = start, EndLba = end });
        }

        var audioFirst = (byte)audioEntries[0].Number;
        var audioLast = (byte)audioEntries[^1].Number;
        return new DiscInfo
        {
            DriveLetter = Normalize(drive),
            FirstTrack = audioFirst,
            LastTrack = audioLast,
            LeadOutLba = audioLeadOut,
            Tracks = tracks,
            MusicBrainzDiscId = DiscIdService.Calculate(audioFirst, audioLast, audioLeadOut, tracks),
        };
    }

    public async Task<RipOutput> RipToWaveAsync(DiscInfo disc, string folder, RipOptions options, IProgress<RipProgress>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        return await Task.Run(() =>
        {
            var files = new List<string>();
            var stats = new RipStats();
            using var handle = Open(disc.DriveLetter);
            var index = 0;
            foreach (var track in disc.Tracks)
            {
                ct.ThrowIfCancellationRequested();
                index++;
                var path = Path.Combine(folder, $"{track.Number:00}.wav");
                RipTrack(handle, disc, track, options, stats, path, index, disc.Tracks.Count, progress, ct);
                files.Add(path);
            }
            return new RipOutput(files, stats);
        }, ct);
    }

    private static void RipTrack(SafeFileHandle handle, DiscInfo disc, DiscTrack track, RipOptions options, RipStats stats, string path, int index, int count, IProgress<RipProgress>? progress, CancellationToken ct)
    {
        var totalBytes = (long)track.SectorCount * RawSectorSize;
        using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        WriteWaveHeader(output, checked((int)totalBytes));

        // Offset correction: shift the read window by the drive's read offset (in samples).
        var cursor = (long)track.StartLba * RawSectorSize + (long)options.ReadOffsetSamples * BytesPerSample;
        var remaining = totalBytes;
        var label = options.SecureMode ? "Securely reading" : "Reading";
        var sinceReport = Stopwatch.StartNew();
        progress?.Report(new RipProgress(index, count, 0, $"{label} track {track.Number:00}"));
        while (remaining > 0)
        {
            ct.ThrowIfCancellationRequested();
            var lba = (int)Math.Floor(cursor / (double)RawSectorSize);
            var within = (int)(cursor - (long)lba * RawSectorSize);
            var sectors = (int)Math.Min(SectorsPerRead, (within + remaining + RawSectorSize - 1) / RawSectorSize);
            var data = ReadRange(handle, lba, sectors, disc.LeadOutLba, options.SecureMode, track.Number, stats);
            var take = (int)Math.Min(remaining, data.Length - within);
            output.Write(data, within, take);
            cursor += take;
            remaining -= take;
            if (sinceReport.Elapsed >= ProgressInterval || remaining == 0)
            {
                progress?.Report(new RipProgress(index, count, (totalBytes - remaining) * 100d / totalBytes, $"{label} track {track.Number:00}"));
                sinceReport.Restart();
            }
        }
        output.Flush(true);
    }

    /// <summary>Reads a sector range; sectors outside the audio area (offset overreach) are returned as silence.</summary>
    private static byte[] ReadRange(SafeFileHandle handle, int lba, int sectors, int leadOut, bool secure, int trackNumber, RipStats stats)
    {
        var result = new byte[sectors * RawSectorSize];
        var first = Math.Max(lba, 0);
        var end = Math.Min(lba + sectors, leadOut);
        if (end <= first) return result;
        var data = secure ? ReadSecure(handle, first, end - first, leadOut, trackNumber, stats) : ReadSectors(handle, first, end - first);
        Buffer.BlockCopy(data, 0, result, (first - lba) * RawSectorSize, data.Length);
        return result;
    }

    private static byte[] ReadSecure(SafeFileHandle handle, int lba, int sectors, int leadOut, int trackNumber, RipStats stats)
    {
        var firstRead = ReadSectors(handle, lba, sectors);
        BustCache(handle, lba, leadOut);
        var secondRead = ReadSectors(handle, lba, sectors);
        if (firstRead.AsSpan().SequenceEqual(secondRead)) return firstRead;

        stats.RereadBlocks++;
        var seen = new Dictionary<string, (byte[] Data, int Count)>();
        void Record(byte[] data)
        {
            var key = Convert.ToBase64String(SHA256.HashData(data));
            seen[key] = seen.TryGetValue(key, out var existing) ? (existing.Data, existing.Count + 1) : (data, 1);
        }
        Record(firstRead);
        Record(secondRead);
        for (var attempt = 0; attempt < MaxSecureRereads; attempt++)
        {
            BustCache(handle, lba, leadOut);
            Record(ReadSectors(handle, lba, sectors));
            var best = seen.Values.MaxBy(v => v.Count);
            if (best.Count >= 2) return best.Data;
        }

        stats.SuspectSectorsByTrack[trackNumber] = stats.SuspectSectorsByTrack.GetValueOrDefault(trackNumber) + sectors;
        return seen.Values.MaxBy(v => v.Count).Data;
    }

    /// <summary>Best effort: read a distant area so the next read comes from the disc rather than the drive's cache.</summary>
    private static void BustCache(SafeFileHandle handle, int lba, int leadOut)
    {
        var far = lba > leadOut / 2 ? 0 : Math.Max(0, leadOut - CacheBustSectors);
        var length = Math.Min(CacheBustSectors, leadOut - far);
        if (length <= 0) return;
        try { ReadSectors(handle, far, length); }
        catch (Win32Exception) { }
    }

    private static byte[] ReadSectors(SafeFileHandle handle, int lba, int sectors)
    {
        var input = new byte[16];
        BitConverter.GetBytes((long)lba * CookedSectorSize).CopyTo(input, 0);
        BitConverter.GetBytes(sectors).CopyTo(input, 8);
        BitConverter.GetBytes(CddaTrackMode).CopyTo(input, 12);
        var data = new byte[sectors * RawSectorSize];
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            if (DeviceIoControl(handle, IoctlCdromRawRead, input, input.Length, data, data.Length, out var returned, IntPtr.Zero) && returned == data.Length) return data;
            Thread.Sleep(100 * attempt);
        }
        throw new Win32Exception(Marshal.GetLastWin32Error(), $"The drive could not read audio sectors at LBA {lba}. Clean the disc and retry.");
    }

    private static SafeFileHandle Open(string drive)
    {
        var normalized = Normalize(drive);
        var h = CreateFile($@"\\.\{normalized}", GenericRead, ShareRead | ShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (h.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), $"Could not open CD drive {normalized}.");
        return h;
    }

    private static string Normalize(string drive)
    {
        var d = drive.Trim().TrimEnd('\\');
        if (d.Length < 2 || d[1] != ':') throw new ArgumentException("Choose a valid CD drive.", nameof(drive));
        return d[..2].ToUpperInvariant();
    }

    private static void WriteWaveHeader(Stream s, int dataLength)
    {
        using var w = new BinaryWriter(s, System.Text.Encoding.ASCII, true);
        w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + dataLength);
        w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16);
        w.Write((short)1);
        w.Write((short)2);
        w.Write(44100);
        w.Write(44100 * 2 * 16 / 8);
        w.Write((short)(2 * 16 / 8));
        w.Write((short)16);
        w.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        w.Write(dataLength);
    }
}
