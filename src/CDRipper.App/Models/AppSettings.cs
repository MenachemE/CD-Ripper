using System.Text.Json.Serialization;
using System.IO;
using CDRipper.Services;

namespace CDRipper.Models;

public sealed class AppSettings
{
    public string AiProvider { get; set; } = "OpenAI";
    /// <summary>Blank means "use the selected provider's default address".</summary>
    public string AiBaseUrl { get; set; } = "";
    public string AiModel { get; set; } = "gpt-4.1-mini";
    public int AiTimeoutSeconds { get; set; } = 90;
    public string ProtectedApiKey { get; set; } = "";
    [JsonIgnore] public string ApiKey { get; set; } = "";

    public string MusicBrainzBaseUrl { get; set; } = WebAddress.Https("musicbrainz.org");
    public string CoverArtBaseUrl { get; set; } = WebAddress.Https("coverartarchive.org");
    public string ContactEmail { get; set; } = "";

    public string NfsServer { get; set; } = "";
    public string NfsExport { get; set; } = "";
    public string NfsMountPoint { get; set; } = @"Z:\";
    public string NfsMountOptions { get; set; } = "anon";
    public bool AutoMountNfs { get; set; }
    public string LocalStagingFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "CD Ripper");
    public bool KeepLocalCopy { get; set; } = true;
    public string OutputFormat { get; set; } = "FLAC";

    public bool SecureMode { get; set; } = true;
    /// <summary>Drive read offset correction in samples (see the AccurateRip drive offset list).</summary>
    public int DriveReadOffset { get; set; }
    public bool VerifyAccurateRip { get; set; } = true;
    public string FileNameTemplate { get; set; } = "{track:00} - {title}";
}
