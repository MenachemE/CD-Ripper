using CDRipper.Models;
using System.Linq;

namespace CDRipper.Services;

public static class MetadataMerger
{
    public static AlbumMetadata Merge(AlbumMetadata? officialData, AlbumMetadata? aiData, int trackCount)
    {
        var official = officialData ?? new(); var ai = aiData ?? new();
        string Pick(string first, string second) => !string.IsNullOrWhiteSpace(first) ? first.Trim() : second.Trim();
        var result = new AlbumMetadata
        {
            Artist=Pick(official.Artist, ai.Artist), Album=Pick(official.Album, ai.Album), Date=Pick(official.Date, ai.Date),
            Label=Pick(official.Label, ai.Label), CatalogNumber=Pick(official.CatalogNumber, ai.CatalogNumber),
            Barcode=Pick(official.Barcode, ai.Barcode), ReleaseId=official.ReleaseId, OtherText=ai.OtherText,
            CoverPath=Pick(official.CoverPath, ai.CoverPath), SourceSummary = officialData is null ? "AI cover reading" : aiData is null ? "Official MusicBrainz disc match" : "MusicBrainz official metadata, with AI filling blanks"
        };
        for (var i=1; i<=trackCount; i++)
        {
            var o=official.Tracks.FirstOrDefault(t=>t.Number==i); var a=ai.Tracks.FirstOrDefault(t=>t.Number==i);
            result.Tracks.Add(new TrackMetadata { Number=i, Title=Pick(o?.Title??"", a?.Title??$"Track {i:00}"), Artist=Pick(o?.Artist??"", a?.Artist??result.Artist), Duration=o?.Duration??a?.Duration??"" });
        }
        return result;
    }
}
