using System.Net.Http;
using System.Net.Http.Headers;
using System.IO;
using System.Text.Json;
using CDRipper.Models;

namespace CDRipper.Services;

public sealed class MusicBrainzService
{
    public async Task<AlbumMetadata?> FindAsync(DiscInfo disc, AlbumMetadata? hint, AppSettings settings, CancellationToken ct)
    {
        using var client=CreateClient(settings);
        if (!string.IsNullOrWhiteSpace(disc.MusicBrainzDiscId))
        {
            var byDisc=await Get(client,$"{settings.MusicBrainzBaseUrl.TrimEnd('/')}/ws/2/discid/{Uri.EscapeDataString(disc.MusicBrainzDiscId)}?inc=recordings+artist-credits+labels&fmt=json",ct,false);
            if(byDisc is not null && byDisc.Value.TryGetProperty("releases",out var releases)&&releases.GetArrayLength()>0)
            {
                var id=releases[0].GetProperty("id").GetString(); if(!string.IsNullOrWhiteSpace(id)) return await GetRelease(client,id,settings,ct);
            }
        }
        if(hint is null||string.IsNullOrWhiteSpace(hint.Album)) return null;
        var query=$"release:{hint.Album}"+(string.IsNullOrWhiteSpace(hint.Artist)?"":$" AND artist:{hint.Artist}");
        var search=await Get(client,$"{settings.MusicBrainzBaseUrl.TrimEnd('/')}/ws/2/release/?query={Uri.EscapeDataString(query)}&limit=5&fmt=json",ct,false);
        if(search is null||!search.Value.TryGetProperty("releases",out var found)||found.GetArrayLength()==0) return null;
        var best=found.EnumerateArray().OrderByDescending(x=>x.TryGetProperty("score",out var score)?score.GetInt32():0).First(); var releaseId=best.GetProperty("id").GetString();
        return string.IsNullOrWhiteSpace(releaseId)?null:await GetRelease(client,releaseId,settings,ct);
    }
    public async Task<string?> DownloadCoverAsync(string releaseId,string destination,AppSettings settings,CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(releaseId)) return null; using var client=CreateClient(settings);
        using var response=await client.GetAsync($"{settings.CoverArtBaseUrl.TrimEnd('/')}/release/{Uri.EscapeDataString(releaseId)}/front-500",ct);
        if(!response.IsSuccessStatusCode) return null; Directory.CreateDirectory(Path.GetDirectoryName(destination)!); await using var file=File.Create(destination); await response.Content.CopyToAsync(file,ct); return destination;
    }
    private static async Task<AlbumMetadata?> GetRelease(HttpClient client,string id,AppSettings settings,CancellationToken ct)
    {
        var root=await Get(client,$"{settings.MusicBrainzBaseUrl.TrimEnd('/')}/ws/2/release/{Uri.EscapeDataString(id)}?inc=recordings+artist-credits+labels&fmt=json",ct,true); if(root is null)return null; var r=root.Value;
        var album=new AlbumMetadata { ReleaseId=id, Album=Str(r,"title"),Date=Str(r,"date"),Barcode=Str(r,"barcode") };
        if(r.TryGetProperty("artist-credit",out var credits)&&credits.GetArrayLength()>0) album.Artist=credits[0].TryGetProperty("name",out var name)?name.GetString()??"":"";
        if(r.TryGetProperty("label-info",out var labels)&&labels.GetArrayLength()>0){var li=labels[0];album.CatalogNumber=Str(li,"catalog-number");if(li.TryGetProperty("label",out var label))album.Label=Str(label,"name");}
        var number=1;if(r.TryGetProperty("media",out var media))foreach(var medium in media.EnumerateArray())if(medium.TryGetProperty("tracks",out var tracks))foreach(var track in tracks.EnumerateArray())
        {
            var title=Str(track,"title");var artist=album.Artist;if(track.TryGetProperty("recording",out var recording)){title=Str(recording,"title") is { Length:>0 } rt?rt:title;if(recording.TryGetProperty("artist-credit",out var tc)&&tc.GetArrayLength()>0)artist=Str(tc[0],"name");}
            var duration=track.TryGetProperty("length",out var len)&&len.TryGetInt32(out var ms)?TimeSpan.FromMilliseconds(ms).ToString(@"mm\:ss"):"";album.Tracks.Add(new TrackMetadata{Number=number++,Title=title,Artist=artist,Duration=duration});
        }
        return album;
    }
    private static HttpClient CreateClient(AppSettings s){var c=new HttpClient{Timeout=TimeSpan.FromSeconds(30)};var contact=string.IsNullOrWhiteSpace(s.ContactEmail)?"https://github.com/MenachemErps/CD_Ripper":s.ContactEmail;c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CDRipper","1.0"));c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue($"({contact})"));return c;}
    private static async Task<JsonElement?> Get(HttpClient c,string url,CancellationToken ct,bool throwOnError){using var response=await c.GetAsync(url,ct);if(!response.IsSuccessStatusCode){if(throwOnError)throw new HttpRequestException($"MusicBrainz returned {(int)response.StatusCode} {response.ReasonPhrase}");return null;}return JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct)).RootElement.Clone();}
    private static string Str(JsonElement e,string name)=>e.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString()??"":"";
}
