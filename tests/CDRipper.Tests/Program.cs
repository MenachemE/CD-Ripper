using CDRipper.Models;
using CDRipper.Services;

var failures = new List<string>();

void Test(string name, Action action)
{
    try { action(); Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failures.Add($"FAIL {name}: {ex.Message}"); Console.Error.WriteLine(failures[^1]); }
}

void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected '{expected}', got '{actual}'.");
}

// ---- Metadata & paths ----
Test("official metadata wins and AI fills blanks", () =>
{
    var official = new AlbumMetadata { Artist = "Official Artist", Album = "", Label = "Official Label", Tracks = new([new TrackMetadata { Number = 1, Title = "Official One" }]) };
    var ai = new AlbumMetadata { Artist = "AI Artist", Album = "AI Album", Label = "AI Label", Tracks = new([new TrackMetadata { Number = 1, Title = "AI One" }, new TrackMetadata { Number = 2, Title = "AI Two" }]) };
    var result = MetadataMerger.Merge(official, ai, 2);
    Equal("Official Artist", result.Artist);
    Equal("AI Album", result.Album);
    Equal("Official Label", result.Label);
    Equal("Official One", result.Tracks[0].Title);
    Equal("AI Two", result.Tracks[1].Title);
});
Test("unsafe path characters are replaced", () =>
{
    var value = PathSafety.Segment("  Album: A/B?  ");
    if (value.Contains(':') || value.Contains('/') || value.Contains('?')) throw new Exception(value);
});
Test("reserved Windows name is escaped", () => Equal("_CON", PathSafety.Segment("CON")));
Test("file name template fills placeholders", () =>
    Equal("03 - A - Song", FileNamer.Format("{track:00} - {artist} - {title}", new AlbumMetadata { Artist = "A" }, new TrackMetadata { Number = 3, Title = "Song" }, 10)));
Test("blank template falls back to default", () =>
    Equal("07 - Song", FileNamer.Format("", new AlbumMetadata(), new TrackMetadata { Number = 7, Title = "Song" }, 10)));

// ---- Web addresses ----
Test("default web addresses are absolute and well formed", () =>
{
    var settings = new AppSettings();
    Equal("musicbrainz.org", new Uri(settings.MusicBrainzBaseUrl).Host);
    Equal("coverartarchive.org", new Uri(settings.CoverArtBaseUrl).Host);
    foreach (var preset in AiProviders.All)
    {
        if (preset.DefaultBaseUrl.Length > 0 && !Uri.TryCreate(preset.DefaultBaseUrl, UriKind.Absolute, out _)) throw new Exception($"{preset.Name} base URL is invalid: {preset.DefaultBaseUrl}");
        if (preset.KeyPageUrl.Length > 0 && !Uri.TryCreate(preset.KeyPageUrl, UriKind.Absolute, out _)) throw new Exception($"{preset.Name} key page URL is invalid: {preset.KeyPageUrl}");
    }
});

// ---- AI ----
Test("fenced AI JSON is parsed", () =>
{
    var value = AiResponseParser.Parse("""
```json
{"artist":"A","album":"B","tracks":[{"number":1,"title":"Song","artist":"A"}]}
```
""");
    Equal("A", value.Artist);
    Equal("Song", value.Tracks[0].Title);
});
Test("provider names saved by older versions still load", () =>
{
    Equal("OpenAI", AiProviders.Find("OpenAI compatible").Name);
    Equal("Google Gemini", AiProviders.Find("Gemini").Name);
});
Test("leftover URL from another provider is ignored", () =>
    Equal("api.anthropic.com", AiProviders.ResolveBaseUrl(AiProviders.Find("Anthropic"), WebAddress.Https("api.openai.com/v1")).Host));
Test("plain http is refused for remote AI servers", () =>
{
    try { AiProviders.ResolveBaseUrl(AiProviders.Find("Custom (OpenAI-compatible)"), WebAddress.Http("example.com/v1")); }
    catch (AiServiceException) { return; }
    throw new Exception("Expected AiServiceException");
});
Test("http is allowed for local servers", () =>
    Equal("localhost", AiProviders.ResolveBaseUrl(AiProviders.Find("Ollama (local)"), "").Host));
Test("Azure endpoint gets the OpenAI v1 path", () =>
    Equal(WebAddress.Https("x.openai.azure.com/openai/v1"), AiProviders.ResolveBaseUrl(AiProviders.Find("Azure OpenAI"), WebAddress.Https("x.openai.azure.com")).ToString()));

// ---- Disc IDs & AccurateRip ----
var twoTrackDisc = new DiscInfo
{
    FirstTrack = 1, LastTrack = 2, LeadOutLba = 30000,
    Tracks = [new DiscTrack { Number = 1, StartLba = 0, EndLba = 15000 }, new DiscTrack { Number = 2, StartLba = 15000, EndLba = 30000 }],
};
Test("MusicBrainz disc ID has expected URL-safe length", () =>
{
    var id = DiscIdService.Calculate(1, 2, 30000, twoTrackDisc.Tracks);
    Equal(28, id.Length);
    if (id.Contains('+') || id.Contains('/') || id.Contains('=')) throw new Exception(id);
});
Test("AccurateRip disc IDs", () =>
{
    var (id1, id2, _) = AccurateRipService.ComputeDiscIds(twoTrackDisc);
    Equal(45000u, id1);
    Equal(120001u, id2);
});
string WriteSamples(params uint[] samples)
{
    var path = Path.GetTempFileName();
    using var stream = File.Create(path);
    stream.Write(new byte[44]);
    foreach (var sample in samples) stream.Write(BitConverter.GetBytes(sample));
    return path;
}
Test("AccurateRip CRC weights samples by position", () =>
{
    var path = WriteSamples(1, 2, 3);
    try
    {
        var (v1, v2) = AccurateRipService.ComputeTrackCrc(path, false, false);
        Equal(14u, v1);
        Equal(14u, v2);
    }
    finally { File.Delete(path); }
});
Test("AccurateRip CRC skips the first and last five sectors of the disc", () =>
{
    var path = WriteSamples(1, 2, 3);
    try { Equal(0u, AccurateRipService.ComputeTrackCrc(path, true, true).V1); }
    finally { File.Delete(path); }
});
Test("AccurateRip database blocks are parsed", () =>
{
    var data = new List<byte> { 2 };
    data.AddRange(new byte[12]);
    data.Add(5); data.AddRange(BitConverter.GetBytes(0x11223344u)); data.AddRange(new byte[4]);
    data.Add(7); data.AddRange(BitConverter.GetBytes(0xAABBCCDDu)); data.AddRange(new byte[4]);
    var pressings = AccurateRipService.Parse(data.ToArray(), 2);
    Equal(1, pressings.Count);
    Equal(0x11223344u, pressings[0].Crc[0]);
    Equal(7, pressings[0].Confidence[1]);
});

if (failures.Count > 0)
{
    Console.Error.WriteLine($"{failures.Count} self-test(s) failed.");
    return 1;
}
Console.WriteLine("All CD Ripper self-tests passed.");
return 0;
