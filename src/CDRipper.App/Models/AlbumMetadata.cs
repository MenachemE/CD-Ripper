using System.Collections.ObjectModel;

namespace CDRipper.Models;

public sealed class AlbumMetadata
{
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string Date { get; set; } = "";
    public string Label { get; set; } = "";
    public string CatalogNumber { get; set; } = "";
    public string Barcode { get; set; } = "";
    public string ReleaseId { get; set; } = "";
    public string OtherText { get; set; } = "";
    public string CoverPath { get; set; } = "";
    public string SourceSummary { get; set; } = "";
    public ObservableCollection<TrackMetadata> Tracks { get; set; } = [];
    public AlbumMetadata Clone() => new()
    {
        Artist = Artist, Album = Album, Date = Date, Label = Label,
        CatalogNumber = CatalogNumber, Barcode = Barcode, ReleaseId = ReleaseId,
        OtherText = OtherText, CoverPath = CoverPath, SourceSummary = SourceSummary,
        Tracks = new(Tracks.Select(t => new TrackMetadata { Number = t.Number, Title = t.Title, Artist = t.Artist, Duration = t.Duration, Verification = t.Verification }))
    };
}

public sealed class TrackMetadata
{
    public int Number { get; set; }
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Duration { get; set; } = "";
    /// <summary>Per-track rip verification summary (AccurateRip / secure read).</summary>
    public string Verification { get; set; } = "";
}
