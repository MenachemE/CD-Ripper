using System.Collections.ObjectModel;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using CDRipper.Models;
using CDRipper.Services;

namespace CDRipper.ViewModels;

/// <summary>State and workflow for the Rip page. All methods are called on the UI thread.</summary>
public sealed class MainViewModel : ObservableBase
{
    private readonly AiMetadataService _ai = new();
    private readonly MusicBrainzService _musicBrainz = new();
    private readonly CdDriveService _drives = new();
    private readonly RipPipeline _pipeline = new();
    private readonly List<string> _photos = [];
    private AlbumMetadata? _aiMetadata;
    private AlbumMetadata? _officialMetadata;
    private AlbumMetadata _current = new();
    private DiscInfo? _disc;
    private CancellationTokenSource? _operation;

    private ImageSource? _coverImage;
    private Brush _heroBrush = new SolidColorBrush(Colors.Transparent);
    private string _artist = "", _album = "", _date = "", _label = "", _catalogNumber = "", _barcode = "";
    private string _sourceSummary = "", _aiStatus = "", _discStatus = "", _ripStatus = "Ready when the disc and album details are loaded.";
    private string _photoSummary = "No photo yet";
    private double _progress;
    private bool _isIdle = true;
    private object? _selectedDrive;
    private int _step;
    private bool _setupHintOpen;
    private bool _batchMode;
    private int _batchCount;

    public SettingsStore Store { get; } = new();
    public AppSettings Settings { get; private set; } = new();
    public ObservableCollection<TrackMetadata> Tracks { get; } = [];
    public ObservableCollection<string> Drives { get; } = [];

    /// <summary>Raised with (title, message, severity) for the window to show in an InfoBar.</summary>
    public event Action<string, string, InfoBarSeverity>? Notify;

    // ---- Bindable state -------------------------------------------------

    public ImageSource? CoverImage { get => _coverImage; private set { if (SetProperty(ref _coverImage, value)) OnPropertyChanged(nameof(CoverPlaceholderVisibility)); } }
    public Visibility CoverPlaceholderVisibility => _coverImage is null ? Visibility.Visible : Visibility.Collapsed;
    public Brush HeroBrush { get => _heroBrush; private set => SetProperty(ref _heroBrush, value); }

    public string Artist { get => _artist; set { if (SetProperty(ref _artist, value ?? "")) RaiseHero(); } }
    public string Album { get => _album; set { if (SetProperty(ref _album, value ?? "")) RaiseHero(); } }
    public string Date { get => _date; set { if (SetProperty(ref _date, value ?? "")) RaiseHero(); } }
    public string Label { get => _label; set { if (SetProperty(ref _label, value ?? "")) RaiseHero(); } }
    public string CatalogNumber { get => _catalogNumber; set => SetProperty(ref _catalogNumber, value ?? ""); }
    public string Barcode { get => _barcode; set => SetProperty(ref _barcode, value ?? ""); }

    public string HeroEyebrow => _disc is null ? "NO DISC" : $"DISC IN {_disc.DriveLetter}" + (_disc.HasHiddenTrack ? "  ·  HIDDEN TRACK FOUND" : "");
    public string HeroTitle => string.IsNullOrWhiteSpace(Album) ? "Ready to rip" : Album;
    public string HeroSubtitle => string.IsNullOrWhiteSpace(Artist) ? "Add a cover photo, then insert the disc" : Artist;
    public string HeroDetails
    {
        get
        {
            var parts = new List<string>();
            if (Date.Length >= 4) parts.Add(Date[..4]);
            if (!string.IsNullOrWhiteSpace(Label)) parts.Add(Label);
            if (Tracks.Count > 0) parts.Add($"{Tracks.Count} tracks");
            if (_disc is not null) parts.Add($"{(int)_disc.TotalDuration.TotalMinutes} min");
            return string.Join("  ·  ", parts);
        }
    }

    public string SourceSummary { get => _sourceSummary; private set => SetProperty(ref _sourceSummary, value); }
    public string PhotoSummary { get => _photoSummary; private set => SetProperty(ref _photoSummary, value); }
    public string AiStatus { get => _aiStatus; private set => SetProperty(ref _aiStatus, value); }
    public string DiscStatus { get => _discStatus; private set => SetProperty(ref _discStatus, value); }
    public string RipStatus { get => _ripStatus; private set => SetProperty(ref _ripStatus, value); }
    public double Progress { get => _progress; private set => SetProperty(ref _progress, value); }
    public bool IsIdle { get => _isIdle; private set { if (SetProperty(ref _isIdle, value)) OnPropertyChanged(nameof(CancelVisibility)); } }
    public Visibility CancelVisibility => IsIdle ? Visibility.Collapsed : Visibility.Visible;
    public object? SelectedDrive { get => _selectedDrive; set => SetProperty(ref _selectedDrive, value); }
    public bool SetupHintOpen { get => _setupHintOpen; set => SetProperty(ref _setupHintOpen, value); }

    /// <summary>Eject after each rip and continue with the next disc automatically.</summary>
    public bool BatchMode
    {
        get => _batchMode;
        set
        {
            if (!SetProperty(ref _batchMode, value)) return;
            Settings.BatchMode = value;
            try { Store.Save(Settings); } catch (Exception) { /* Not critical; the toggle still works this session. */ }
        }
    }

    /// <summary>0 = start, 1 = cover added, 2 = details ready, 3 = ripping, 4 = done.</summary>
    public int Step
    {
        get => _step;
        private set
        {
            if (!SetProperty(ref _step, value)) return;
            OnPropertyChanged(nameof(Step2Opacity));
            OnPropertyChanged(nameof(Step3Opacity));
            OnPropertyChanged(nameof(Step4Opacity));
        }
    }
    public double Step1Opacity => 1.0;
    public double Step2Opacity => Step >= 1 ? 1.0 : 0.45;
    public double Step3Opacity => Step >= 2 ? 1.0 : 0.45;
    public double Step4Opacity => Step >= 3 ? 1.0 : 0.45;

    // ---- Lifecycle ------------------------------------------------------

    public async Task LoadAsync()
    {
        Settings = Store.Load();
        if (Store.LoadWarning is { } warning) Notify?.Invoke("Settings", warning, InfoBarSeverity.Warning);
        _batchMode = Settings.BatchMode;
        OnPropertyChanged(nameof(BatchMode));
        UpdateSetupHint();
        RefreshDrives();
        await StagingCleanup.CleanAsync(Settings.LocalStagingFolder);
        if (Settings.CheckForUpdates) _ = CheckForUpdatesAsync(quiet: true);
    }

    public void SaveSettings(AppSettings settings)
    {
        settings.BatchMode = BatchMode;
        Settings = settings;
        Store.Save(settings);
        UpdateSetupHint();
    }

    public void UpdateSetupHint()
    {
        var preset = AiProviders.Find(Settings.AiProvider);
        SetupHintOpen = preset.RequiresKey && string.IsNullOrWhiteSpace(Settings.ApiKey);
    }

    public async Task CheckForUpdatesAsync(bool quiet)
    {
        var update = await UpdateChecker.CheckAsync(CancellationToken.None);
        if (update is not null)
            Notify?.Invoke("Update available", $"CD Ripper {update.Latest} is available. Download it from {update.Url}", InfoBarSeverity.Informational);
        else if (!quiet)
            Notify?.Invoke("Up to date", $"You have the latest version ({UpdateChecker.CurrentVersion.ToString(3)}).", InfoBarSeverity.Success);
    }

    // ---- Cover photos ---------------------------------------------------

    public async Task SetPhotosAsync(IReadOnlyList<string> paths)
    {
        var usable = paths.Where(File.Exists).Take(4).ToList();
        if (usable.Count == 0) return;
        _photos.Clear();
        _photos.AddRange(usable);
        PhotoSummary = usable.Count == 1 ? Path.GetFileName(usable[0]) : $"{usable.Count} photos (front, back, booklet)";
        await ShowCoverAsync(usable[0]);
        AiStatus = "Photo ready. Read it with AI, or insert the disc.";
        if (Step < 1) Step = 1;
    }

    private async Task ShowCoverAsync(string path)
    {
        try
        {
            var bitmap = new BitmapImage();
            using (var file = File.OpenRead(path))
            using (var stream = file.AsRandomAccessStream())
                await bitmap.SetSourceAsync(stream);
            CoverImage = bitmap;
        }
        catch (Exception)
        {
            CoverImage = null; // e.g. HEIC without the codec. The AI can still read the file.
        }

        if (await CoverPalette.GetAccentAsync(path) is { } accent)
        {
            var brush = new LinearGradientBrush { StartPoint = new Windows.Foundation.Point(0, 0), EndPoint = new Windows.Foundation.Point(1, 1) };
            brush.GradientStops.Add(new GradientStop { Color = ColorHelper.FromArgb(0x70, accent.R, accent.G, accent.B), Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = ColorHelper.FromArgb(0x10, accent.R, accent.G, accent.B), Offset = 1 });
            HeroBrush = brush;
        }
    }

    public async Task AnalyzeAsync()
    {
        if (_photos.Count == 0)
        {
            Notify?.Invoke("Cover photo", "Choose or drop a cover photo first.", InfoBarSeverity.Informational);
            return;
        }
        await RunAsync(async ct =>
        {
            AiStatus = $"Reading the cover with {AiProviders.Find(Settings.AiProvider).Name}…";
            _aiMetadata = await _ai.AnalyzeAsync(_photos, Settings, ct);
            AiStatus = $"AI found {Or(_aiMetadata.Artist, "an unknown artist")} — {Or(_aiMetadata.Album, "unknown album")}" +
                       (_aiMetadata.Tracks.Count > 0 ? $" and {_aiMetadata.Tracks.Count} track titles." : ".");
            ApplyMergedMetadata();
        }, "AI cover reading failed", () => AiStatus = "Analysis stopped. Check Settings → Test connection, then try again.");
    }

    // ---- Disc -----------------------------------------------------------

    public void RefreshDrives()
    {
        var previous = SelectedDrive as string;
        Drives.Clear();
        foreach (var drive in _drives.GetDrives()) Drives.Add(drive);
        SelectedDrive = previous is not null && Drives.Contains(previous) ? previous : Drives.FirstOrDefault();
        DiscStatus = Drives.Count == 0 ? "No optical drive found. Connect one and select Refresh." : "Insert the audio CD, then select Read disc.";
    }

    public Task ReadDiscAsync() => RunAsync(ReadDiscCoreAsync, "Could not read or match the disc",
        () => DiscStatus = "Disc read stopped. Check the disc and drive, then try again.");

    private async Task ReadDiscCoreAsync(CancellationToken ct)
    {
        if (SelectedDrive is not string drive) throw new InvalidOperationException("Connect an optical drive and select Refresh.");
        DiscStatus = "Reading the table of contents…";
        _disc = await Task.Run(() => _drives.ReadDisc(drive), ct);
        var model = string.IsNullOrWhiteSpace(_disc.DriveModel) ? "" : $" in {_disc.DriveModel}";
        DiscStatus = $"{_disc.Tracks.Count} audio tracks, {(int)_disc.TotalDuration.TotalMinutes} min{model}. Looking up the release on MusicBrainz…";
        WarnIfOffsetIsForAnotherDrive();

        _officialMetadata = await _musicBrainz.FindAsync(_disc, _aiMetadata, Settings, ct);
        if (_officialMetadata is not null)
        {
            var coverFile = Path.Combine(Path.GetTempPath(), "CD Ripper", "covers", $"{_officialMetadata.ReleaseId}.jpg");
            var cover = await _musicBrainz.DownloadCoverAsync(_officialMetadata.ReleaseId, coverFile, Settings, ct);
            if (cover is not null)
            {
                _officialMetadata.CoverPath = cover;
                if (_photos.Count == 0) await ShowCoverAsync(cover);
            }
            DiscStatus = $"Matched on MusicBrainz: {_officialMetadata.Artist} — {_officialMetadata.Album}.";
        }
        else
        {
            DiscStatus = _aiMetadata is null
                ? "No MusicBrainz match. Add a cover photo for AI reading, or type the details."
                : "No MusicBrainz match. Using the AI cover reading; please review.";
        }
        if (_disc.HasHiddenTrack)
            DiscStatus += $" There are {TimeSpan.FromSeconds(_disc.HiddenTrackSectors / 75d):m\\:ss} of hidden audio before track 1" +
                          (Settings.RipHiddenTrack ? "; it will be saved as track 00." : " (turned off in Settings).");
        ApplyMergedMetadata();
        OnPropertyChanged(nameof(HeroEyebrow));
    }

    private void WarnIfOffsetIsForAnotherDrive()
    {
        if (_disc is null || string.IsNullOrWhiteSpace(_disc.DriveModel)) return;
        if (string.IsNullOrWhiteSpace(Settings.OffsetDriveModel))
        {
            if (Settings.VerifyAccurateRip && Settings.DriveReadOffset == 0)
                Notify?.Invoke("Drive offset not set",
                    $"For AccurateRip to match, set the read offset for {_disc.DriveModel}. Settings → Ripping → Detect does it automatically with a popular CD.",
                    InfoBarSeverity.Informational);
        }
        else if (!string.Equals(Settings.OffsetDriveModel, _disc.DriveModel, StringComparison.OrdinalIgnoreCase))
        {
            Notify?.Invoke("Different drive",
                $"The read offset ({Settings.DriveReadOffset:+0;-0;0}) was set for {Settings.OffsetDriveModel}, but this disc is in {_disc.DriveModel}. Run Detect in Settings → Ripping.",
                InfoBarSeverity.Warning);
        }
    }

    private void ApplyMergedMetadata()
    {
        var count = _disc?.Tracks.Count ?? 0;
        _current = MetadataMerger.Merge(_officialMetadata, _aiMetadata, count);
        Artist = _current.Artist;
        Album = _current.Album;
        Date = _current.Date;
        Label = _current.Label;
        CatalogNumber = _current.CatalogNumber;
        Barcode = _current.Barcode;
        Tracks.Clear();
        foreach (var track in _current.Tracks)
        {
            if (_disc is not null && track.Number >= 1 && track.Number <= _disc.Tracks.Count)
                track.Duration = _disc.Tracks[track.Number - 1].Duration.ToString(@"m\:ss");
            Tracks.Add(track);
        }
        SourceSummary = string.IsNullOrWhiteSpace(_current.SourceSummary) ? "" : $"Source: {_current.SourceSummary}. Everything is editable.";
        RaiseHero();
        if (Tracks.Count > 0 && Step < 2) Step = 2;
    }

    // ---- Drive offset ---------------------------------------------------

    /// <summary>Detects the read offset with the disc in the selected drive. Returns the result, or null if cancelled.</summary>
    public async Task<OffsetDetectionResult?> DetectOffsetAsync(IProgress<string> progress)
    {
        OffsetDetectionResult? result = null;
        await RunAsync(async ct =>
        {
            if (SelectedDrive is not string drive) throw new InvalidOperationException("Connect an optical drive and choose it on the Rip page.");
            progress.Report("Reading the disc…");
            var disc = _disc is not null && _disc.DriveLetter == drive ? _disc : await Task.Run(() => _drives.ReadDisc(drive), ct);
            result = await new DriveOffsetDetector(_drives).DetectAsync(disc, progress, ct);
            if (result.Found)
            {
                Settings.DriveReadOffset = result.Offset;
                Settings.OffsetDriveModel = result.DriveModel;
                Store.Save(Settings);
            }
        }, "Offset detection failed", () => progress.Report("Stopped."));
        return result;
    }

    // ---- Rip ------------------------------------------------------------

    public async Task RipAsync()
    {
        if (!await RipOnceAsync()) return;
        if (!BatchMode || SelectedDrive is not string drive) return;

        // Batch mode: eject, wait for the next disc, read and match it, and rip it if MusicBrainz knows it.
        while (BatchMode)
        {
            _batchCount++;
            _drives.Eject(drive);
            ResetForNextDisc();
            RipStatus = $"{_batchCount} disc{(_batchCount == 1 ? "" : "s")} done. Insert the next disc (Cancel to stop).";
            var waited = await RunAsync(ct => _drives.WaitForNewDiscAsync(drive, ct), "Batch mode stopped", () => RipStatus = "Batch mode stopped.");
            if (!waited) return;
            if (!await RunAsync(ReadDiscCoreAsync, "Could not read or match the disc", () => DiscStatus = "Disc read stopped.")) return;
            if (_officialMetadata is null || Tracks.Count != _disc?.Tracks.Count)
            {
                Notify?.Invoke("Review needed", "This disc was not found on MusicBrainz. Add a cover photo or type the details, then select Start rip to continue the batch.", InfoBarSeverity.Warning);
                return;
            }
            if (!await RipOnceAsync()) return;
        }
    }

    private async Task<bool> RipOnceAsync()
    {
        var album = BuildAlbum();
        if (RipPipeline.Validate(_disc, album, Settings) is { } problem)
        {
            Notify?.Invoke("Not ready to rip", problem, InfoBarSeverity.Warning);
            return false;
        }

        var progress = new System.Progress<RipProgress>(p =>
        {
            Progress = ((p.TrackNumber - 1) + p.TrackPercent / 100d) / Math.Max(1, p.TrackCount) * 100d;
            RipStatus = p.Message;
        });

        Step = 3;
        foreach (var track in Tracks) track.Verification = "";
        return await RunAsync(async ct =>
        {
            var result = await _pipeline.RunAsync(_disc!, album, Settings, progress, stage => RipStatus = stage, ct);
            foreach (var track in Tracks)
                if (result.TrackVerification.TryGetValue(track.Number, out var text)) track.Verification = text;
            Progress = 100;
            Step = 4;
            var where = result.ExportedTo ?? result.LocalFolder;
            RipStatus = $"Done: {result.Files.Count} tracks saved to {where}.";
            var severity = result.Stats.TotalSuspectSectors > 0 || (result.AccurateRip is { DiscFound: true } ar && ar.Tracks.Any(t => !t.Matched))
                ? InfoBarSeverity.Warning
                : InfoBarSeverity.Success;
            Notify?.Invoke($"Rip complete: {album.Album}", $"{result.Summary} Saved to {where}.", severity);
        }, "The rip did not complete", () => RipStatus = "Stopped. Temporary files are cleaned up the next time the app starts.");
    }

    private void ResetForNextDisc()
    {
        _photos.Clear();
        _aiMetadata = null;
        _officialMetadata = null;
        _current = new AlbumMetadata();
        _disc = null;
        Tracks.Clear();
        Artist = Album = Date = Label = CatalogNumber = Barcode = "";
        SourceSummary = "";
        PhotoSummary = "No photo yet";
        AiStatus = "";
        CoverImage = null;
        HeroBrush = new SolidColorBrush(Colors.Transparent);
        Progress = 0;
        Step = 0;
        OnPropertyChanged(nameof(HeroEyebrow));
    }

    private AlbumMetadata BuildAlbum()
    {
        var cover = File.Exists(_current.CoverPath) ? _current.CoverPath : _photos.FirstOrDefault() ?? "";
        return new AlbumMetadata
        {
            Artist = Artist.Trim(),
            Album = Album.Trim(),
            Date = Date.Trim(),
            Label = Label.Trim(),
            CatalogNumber = CatalogNumber.Trim(),
            Barcode = Barcode.Trim(),
            ReleaseId = _current.ReleaseId,
            CoverPath = cover,
            SourceSummary = _current.SourceSummary,
            Tracks = new(Tracks.Select(t => new TrackMetadata { Number = t.Number, Title = t.Title.Trim(), Artist = t.Artist.Trim(), Duration = t.Duration })),
        };
    }

    public void Cancel() => _operation?.Cancel();

    // ---- Helpers --------------------------------------------------------

    /// <summary>Runs work with a fresh cancellation token. Returns true if it completed without error or cancellation.</summary>
    private async Task<bool> RunAsync(Func<CancellationToken, Task> work, string errorTitle, Action onStopped)
    {
        _operation?.Dispose();
        _operation = new CancellationTokenSource();
        IsIdle = false;
        try
        {
            await work(_operation.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            onStopped();
            return false;
        }
        catch (Exception ex)
        {
            onStopped();
            Notify?.Invoke(errorTitle, ex.Message, InfoBarSeverity.Error);
            return false;
        }
        finally
        {
            IsIdle = true;
        }
    }

    private void RaiseHero()
    {
        OnPropertyChanged(nameof(HeroTitle));
        OnPropertyChanged(nameof(HeroSubtitle));
        OnPropertyChanged(nameof(HeroDetails));
    }

    private static string Or(string value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;
}
