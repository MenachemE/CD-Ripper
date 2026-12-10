using System.Net;
using System.Text;
using System.Text.Json;
using CDRipper.Models;

namespace CDRipper.Services;

/// <summary>Looks up official release data on MusicBrainz and front covers on the Cover Art Archive.</summary>
public sealed class MusicBrainzService
{
    private const string Includes = "artist-credits+recordings+labels";
    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    // MusicBrainz allows about one request per second per client.
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTime _lastRequest = DateTime.MinValue;

    public async Task<AlbumMetadata?> FindAsync(DiscInfo disc, AlbumMetadata? ai, AppSettings settings, CancellationToken ct)
    {
        var baseUrl = settings.MusicBrainzBaseUrl.TrimEnd('/');
        var lookup = $"{baseUrl}/ws/2/discid/{Uri.EscapeDataString(disc.MusicBrainzDiscId)}?toc={DiscIdService.BuildToc(disc)}&cdstubs=no&inc={Includes}&fmt=json";
        var candidates = new List<JsonElement>();
        var root = await GetJsonAsync(lookup, settings, ct);
        if (root is { } r)
        {
            if (r.TryGetProperty("releases", out var releases) && releases.ValueKind == JsonValueKind.Array) candidates.AddRange(releases.EnumerateArray());
            else if (r.TryGetProperty("media", out _)) candidates.Add(r);
        }

        var best = PickBest(candidates, disc, ai);
        if (best is null && ai is not null) best = await SearchFromCoverAsync(baseUrl, disc, ai, settings, ct);
        return best is { } release ? Map(release.Release, release.Medium) : null;
    }

    public async Task<string?> DownloadCoverAsync(string releaseId, string destination, AppSettings settings, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(releaseId)) return null;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{settings.CoverArtBaseUrl.TrimEnd('/')}/release/{Uri.EscapeDataString(releaseId)}/front-500");
            request.Headers.UserAgent.ParseAdd(UserAgent(settings));
            using var response = await Http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using (var file = File.Create(destination))
                await response.Content.CopyToAsync(file, ct);
            return destination;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private async Task<(JsonElement Release, JsonElement Medium)?> SearchFromCoverAsync(string baseUrl, DiscInfo disc, AlbumMetadata ai, AppSettings settings, CancellationToken ct)
    {
        var digits = new string(ai.Barcode.Where(char.IsDigit).ToArray());
        string query;
        if (digits.Length >= 8) query = $"barcode:{digits}";
        else if (!string.IsNullOrWhiteSpace(ai.Album) && !string.IsNullOrWhiteSpace(ai.Artist))
            query = $"release:\"{Escape(ai.Album)}\" AND artist:\"{Escape(ai.Artist)}\" AND tracks:{disc.Tracks.Count}";
        else return null;

        var search = await GetJsonAsync($"{baseUrl}/ws/2/release?query={Uri.EscapeDataString(query)}&limit=5&fmt=json", settings, ct);
        if (search is not { } s || !s.TryGetProperty("releases", out var hits) || hits.ValueKind != JsonValueKind.Array) return null;

        var full = new List<JsonElement>();
        foreach (var hit in hits.EnumerateArray().Take(3))
        {
            if (hit.TryGetProperty("score", out var score) && score.ValueKind == JsonValueKind.Number && score.GetInt32() < 80) continue;
            var id = Str(hit, "id");
            if (id.Length == 0) continue;
            if (await GetJsonAsync($"{baseUrl}/ws/2/release/{id}?inc={Includes}&fmt=json", settings, ct) is { } release) full.Add(release);
        }
        return PickBest(full, disc, ai);
    }

    internal static (JsonElement Release, JsonElement Medium)? PickBest(IEnumerable<JsonElement> releases, DiscInfo disc, AlbumMetadata? ai)
    {
        (JsonElement, JsonElement)? best = null;
        var bestScore = 0;
        foreach (var release in releases)
        {
            if (!release.TryGetProperty("media", out var media) || media.ValueKind != JsonValueKind.Array) continue;
            foreach (var medium in media.EnumerateArray())
            {
                var score = 0;
                var trackCount = medium.TryGetProperty("tracks", out var tracks) && tracks.ValueKind == JsonValueKind.Array ? tracks.GetArrayLength() : 0;
                if (trackCount == disc.Tracks.Count) score += 10; else continue;
                if (medium.TryGetProperty("discs", out var discs) && discs.ValueKind == JsonValueKind.Array
                    && discs.EnumerateArray().Any(d => Str(d, "id") == disc.MusicBrainzDiscId)) score += 20;
                if (ai is not null)
                {
                    if (Similar(Str(release, "title"), ai.Album)) score += 5;
                    if (Similar(ArtistCredit(release), ai.Artist)) score += 5;
                    var barcode = new string(ai.Barcode.Where(char.IsDigit).ToArray());
                    if (barcode.Length > 0 && Str(release, "barcode") == barcode) score += 10;
                }
                if (score > bestScore) { bestScore = score; best = (release, medium); }
            }
        }
        return best;
    }

    internal static AlbumMetadata Map(JsonElement release, JsonElement medium)
    {
        var album = new AlbumMetadata
        {
            Artist = ArtistCredit(release),
            Album = Str(release, "title"),
            Date = Str(release, "date"),
            Barcode = Str(release, "barcode"),
            ReleaseId = Str(release, "id"),
            SourceSummary = "MusicBrainz",
        };
        if (release.TryGetProperty("label-info", out var labels) && labels.ValueKind == JsonValueKind.Array && labels.GetArrayLength() > 0)
        {
            var first = labels[0];
            album.CatalogNumber = Str(first, "catalog-number");
            if (first.TryGetProperty("label", out var label) && label.ValueKind == JsonValueKind.Object) album.Label = Str(label, "name");
        }
        if (medium.TryGetProperty("tracks", out var tracks) && tracks.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var track in tracks.EnumerateArray())
            {
                index++;
                var trackArtist = ArtistCredit(track);
                if (trackArtist.Length == 0 && track.TryGetProperty("recording", out var recording)) trackArtist = ArtistCredit(recording);
                var title = Str(track, "title");
                if (title.Length == 0 && track.TryGetProperty("recording", out var rec)) title = Str(rec, "title");
                album.Tracks.Add(new TrackMetadata { Number = index, Title = title, Artist = trackArtist });
            }
        }
        return album;
    }

    internal static string ArtistCredit(JsonElement element)
    {
        if (!element.TryGetProperty("artist-credit", out var credits) || credits.ValueKind != JsonValueKind.Array) return "";
        var sb = new StringBuilder();
        foreach (var credit in credits.EnumerateArray())
        {
            sb.Append(Str(credit, "name"));
            sb.Append(Str(credit, "joinphrase", trim: false));
        }
        return sb.ToString().Trim();
    }

    private async Task<JsonElement?> GetJsonAsync(string url, AppSettings settings, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            await Gate.WaitAsync(ct);
            HttpResponseMessage response;
            try
            {
                var wait = _lastRequest.AddMilliseconds(1100) - DateTime.UtcNow;
                if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.UserAgent.ParseAdd(UserAgent(settings));
                request.Headers.Accept.ParseAdd("application/json");
                response = await Http.SendAsync(request, ct);
                _lastRequest = DateTime.UtcNow;
            }
            finally
            {
                Gate.Release();
            }

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                if (response.StatusCode == HttpStatusCode.ServiceUnavailable && attempt == 1)
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), ct);
                    continue;
                }
                response.EnsureSuccessStatusCode();
                using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                return document.RootElement.Clone();
            }
        }
        return null;
    }

    private static string UserAgent(AppSettings settings)
    {
        var version = typeof(MusicBrainzService).Assembly.GetName().Version?.ToString(3) ?? "2.1.0";
        var contact = string.IsNullOrWhiteSpace(settings.ContactEmail) ? WebAddress.Https("github.com/MenachemE/CD-Ripper") : settings.ContactEmail.Trim();
        return $"CDRipper/{version} ( {contact} )";
    }

    private static bool Similar(string a, string b)
    {
        static string Norm(string s) => new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        var x = Norm(a);
        var y = Norm(b);
        return x.Length > 0 && y.Length > 0 && (x.Contains(y) || y.Contains(x));
    }

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");

    private static string Str(JsonElement element, string name, bool trim = true)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return "";
        var text = value.GetString() ?? "";
        return trim ? text.Trim() : text;
    }
}
