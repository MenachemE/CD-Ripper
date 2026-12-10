using CDRipper.Models;

namespace CDRipper.Services;

/// <summary>Encodes ripped WAV files to the chosen format and tags them.</summary>
public sealed class EncoderService
{
    public static string BundledFlacPath => Path.Combine(AppContext.BaseDirectory, "tools", "flac.exe");

    public static string Extension(string format) => format.ToUpperInvariant() switch
    {
        "MP3" => ".mp3",
        "OPUS" => ".opus",
        "WAV" => ".wav",
        _ => ".flac",
    };

    public static string NormalizeFormat(string? format)
        => OutputFormats.All.FirstOrDefault(f => f.Equals(format, StringComparison.OrdinalIgnoreCase)) ?? OutputFormats.Flac;

    /// <summary>Encodes tracks 1..N (the WAV list is in disc order).</summary>
    public async Task<IReadOnlyList<string>> EncodeAsync(IReadOnlyList<string> waveFiles, AlbumMetadata album, string destination, AppSettings settings, IProgress<RipProgress>? progress, CancellationToken ct)
    {
        var result = new List<string>();
        for (var i = 0; i < waveFiles.Count; i++)
        {
            var number = i + 1;
            var track = album.Tracks.FirstOrDefault(x => x.Number == number)
                ?? new TrackMetadata { Number = number, Title = $"Track {number:00}", Artist = album.Artist };
            progress?.Report(new RipProgress(number, waveFiles.Count, 0, $"Encoding track {number:00} to {NormalizeFormat(settings.OutputFormat)}"));
            result.Add(await EncodeTrackAsync(waveFiles[i], album, track, waveFiles.Count, destination, settings, result, ct));
            progress?.Report(new RipProgress(number, waveFiles.Count, 100, $"Encoded track {number:00}"));
        }
        return result;
    }

    /// <summary>Encodes one track. <paramref name="alreadyWritten"/> is used to avoid duplicate file names.</summary>
    public async Task<string> EncodeTrackAsync(string waveFile, AlbumMetadata album, TrackMetadata track, int trackTotal, string destination, AppSettings settings, IReadOnlyCollection<string> alreadyWritten, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var format = NormalizeFormat(settings.OutputFormat);
        var encoder = ResolveEncoder(format, settings);
        Directory.CreateDirectory(destination);
        var cover = EmbeddableCover(album.CoverPath);
        var output = UniquePath(destination, FileNamer.Format(settings.FileNameTemplate, album, track, trackTotal), Extension(format), track.Number, alreadyWritten);

        if (format == OutputFormats.Wav)
        {
            File.Copy(waveFile, output, overwrite: false);
        }
        else
        {
            var args = format switch
            {
                OutputFormats.Mp3 => Mp3Args(album, track, trackTotal, cover, waveFile, output),
                OutputFormats.Opus => OpusArgs(album, track, trackTotal, cover, waveFile, output),
                _ => FlacArgs(album, track, trackTotal, cover, waveFile, output),
            };
            await ProcessRunner.RunAsync(encoder!, args, $"{format} encoder", ct);
        }

        if (!File.Exists(output) || new FileInfo(output).Length == 0) throw new IOException($"The {format} encoder did not produce {Path.GetFileName(output)}.");
        return output;
    }

    internal static string? ResolveEncoder(string format, AppSettings settings)
    {
        switch (NormalizeFormat(format))
        {
            case OutputFormats.Wav:
                return null;
            case OutputFormats.Mp3:
                if (File.Exists(settings.Mp3EncoderPath)) return settings.Mp3EncoderPath;
                throw new FileNotFoundException("MP3 output needs the LAME encoder. Download lame.exe and choose it in Settings → Ripping.");
            case OutputFormats.Opus:
                if (File.Exists(settings.OpusEncoderPath)) return settings.OpusEncoderPath;
                throw new FileNotFoundException("Opus output needs opusenc.exe from opus-tools. Download it and choose it in Settings → Ripping.");
            default:
                if (File.Exists(BundledFlacPath)) return BundledFlacPath;
                throw new FileNotFoundException("The FLAC encoder is missing. Reinstall CD Ripper using the complete installer.", BundledFlacPath);
        }
    }

    private static string ArtistOf(AlbumMetadata album, TrackMetadata track) => string.IsNullOrWhiteSpace(track.Artist) ? album.Artist : track.Artist;

    private static string? EmbeddableCover(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".jpg" or ".jpeg" or ".png" ? path : null;
    }

    internal static List<string> FlacArgs(AlbumMetadata album, TrackMetadata track, int total, string? cover, string input, string output)
    {
        var args = new List<string> { "-8", "-f", "--silent", "--verify" };
        void Tag(string key, string? value) { if (!string.IsNullOrWhiteSpace(value)) args.Add($"--tag={key}={value}"); }
        Tag("TITLE", track.Title);
        Tag("ARTIST", ArtistOf(album, track));
        Tag("ALBUM", album.Album);
        Tag("ALBUMARTIST", album.Artist);
        Tag("TRACKNUMBER", track.Number.ToString());
        Tag("TRACKTOTAL", total.ToString());
        Tag("DATE", album.Date);
        Tag("LABEL", album.Label);
        Tag("CATALOGNUMBER", album.CatalogNumber);
        Tag("BARCODE", album.Barcode);
        Tag("MUSICBRAINZ_ALBUMID", album.ReleaseId);
        if (cover is not null) args.Add($"--picture={cover}");
        args.Add($"--output-name={output}");
        args.Add(input);
        return args;
    }

    internal static List<string> Mp3Args(AlbumMetadata album, TrackMetadata track, int total, string? cover, string input, string output)
    {
        var args = new List<string> { "-V", "0", "--quiet", "--add-id3v2" };
        void Opt(string flag, string? value) { if (!string.IsNullOrWhiteSpace(value)) { args.Add(flag); args.Add(value); } }
        Opt("--tt", track.Title);
        Opt("--ta", ArtistOf(album, track));
        Opt("--tl", album.Album);
        Opt("--ty", album.Date.Length >= 4 ? album.Date[..4] : "");
        Opt("--tn", $"{track.Number}/{total}");
        Opt("--tv", string.IsNullOrWhiteSpace(album.Artist) ? null : $"TPE2={album.Artist}");
        Opt("--ti", cover);
        args.Add(input);
        args.Add(output);
        return args;
    }

    internal static List<string> OpusArgs(AlbumMetadata album, TrackMetadata track, int total, string? cover, string input, string output)
    {
        var args = new List<string> { "--quiet", "--bitrate", "160" };
        void Opt(string flag, string? value) { if (!string.IsNullOrWhiteSpace(value)) { args.Add(flag); args.Add(value); } }
        Opt("--title", track.Title);
        Opt("--artist", ArtistOf(album, track));
        Opt("--album", album.Album);
        Opt("--date", album.Date);
        Opt("--tracknumber", track.Number.ToString());
        Opt("--comment", $"TRACKTOTAL={total}");
        Opt("--comment", string.IsNullOrWhiteSpace(album.Artist) ? null : $"ALBUMARTIST={album.Artist}");
        Opt("--comment", string.IsNullOrWhiteSpace(album.ReleaseId) ? null : $"MUSICBRAINZ_ALBUMID={album.ReleaseId}");
        Opt("--picture", cover);
        args.Add(input);
        args.Add(output);
        return args;
    }

    private static string UniquePath(string folder, string baseName, string extension, int number, IReadOnlyCollection<string> existing)
    {
        var path = Path.Combine(folder, baseName + extension);
        return existing.Contains(path, StringComparer.OrdinalIgnoreCase) || File.Exists(path)
            ? Path.Combine(folder, $"{baseName} ({number}){extension}")
            : path;
    }
}
