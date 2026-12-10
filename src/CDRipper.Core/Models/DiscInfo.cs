namespace CDRipper.Models;

public sealed class DiscInfo
{
    public string DriveLetter { get; set; } = "";
    /// <summary>Drive vendor and model, e.g. "HL-DT-ST BD-RE WH16NS60". Empty if Windows could not report it.</summary>
    public string DriveModel { get; set; } = "";
    public byte FirstTrack { get; set; }
    public byte LastTrack { get; set; }
    public int LeadOutLba { get; set; }
    public string MusicBrainzDiscId { get; set; } = "";
    public IReadOnlyList<DiscTrack> Tracks { get; set; } = [];

    public TimeSpan TotalDuration => TimeSpan.FromSeconds(Tracks.Sum(t => t.SectorCount) / 75d);

    /// <summary>
    /// Sectors of audio hidden before track 1 (HTOA). Track 1 normally starts at LBA 0, right after the
    /// standard 2-second pregap; anything earlier is extra pregap that some CDs use for a hidden song.
    /// </summary>
    public int HiddenTrackSectors => Tracks.Count > 0 ? Math.Max(0, Tracks[0].StartLba) : 0;

    /// <summary>At least 2 seconds of hidden pregap; shorter gaps are almost always silence.</summary>
    public bool HasHiddenTrack => HiddenTrackSectors >= 150;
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
