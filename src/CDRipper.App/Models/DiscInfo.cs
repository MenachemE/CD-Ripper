namespace CDRipper.Models;

public sealed class DiscInfo
{
    public string DriveLetter { get; set; } = "";
    public byte FirstTrack { get; set; }
    public byte LastTrack { get; set; }
    public int LeadOutLba { get; set; }
    public string MusicBrainzDiscId { get; set; } = "";
    public IReadOnlyList<DiscTrack> Tracks { get; set; } = [];
}

public sealed class DiscTrack
{
    public int Number { get; set; }
    public int StartLba { get; set; }
    public int EndLba { get; set; }
    public int SectorCount => EndLba - StartLba;
    public TimeSpan Duration => TimeSpan.FromSeconds(SectorCount / 75d);
}

public sealed record RipProgress(int TrackNumber, int TrackCount, double TrackPercent, string Message);
