using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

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
        Tracks = new(Tracks.Select(t => t.Clone())),
    };
}

/// <summary>One track. Raises change notifications so the UI updates when titles or verification change.</summary>
public sealed class TrackMetadata : INotifyPropertyChanged
{
    private int _number;
    private string _title = "";
    private string _artist = "";
    private string _duration = "";
    private string _verification = "";

    public int Number { get => _number; set => Set(ref _number, value); }
    public string Title { get => _title; set => Set(ref _title, value ?? ""); }
    public string Artist { get => _artist; set => Set(ref _artist, value ?? ""); }
    public string Duration { get => _duration; set => Set(ref _duration, value ?? ""); }

    /// <summary>Per-track rip verification summary (AccurateRip / secure read).</summary>
    public string Verification { get => _verification; set => Set(ref _verification, value ?? ""); }

    public event PropertyChangedEventHandler? PropertyChanged;

    public TrackMetadata Clone() => new() { Number = Number, Title = Title, Artist = Artist, Duration = Duration, Verification = Verification };

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
