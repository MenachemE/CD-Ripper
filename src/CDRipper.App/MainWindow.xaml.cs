using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.IO;
using Microsoft.Win32;
using Wpf.Ui.Controls;
using CDRipper.Models;
using CDRipper.Services;

namespace CDRipper;

public partial class MainWindow : FluentWindow
{
    private readonly SettingsStore _settingsStore = new();
    private readonly AiMetadataService _ai = new();
    private readonly MusicBrainzService _musicBrainz = new();
    private readonly CdDriveService _cd = new();
    private readonly FlacEncoderService _flac = new();
    private readonly NfsExportService _nfs = new();
    private AppSettings _settings = new();
    private AlbumMetadata? _aiMetadata;
    private AlbumMetadata? _officialMetadata;
    private AlbumMetadata _current = new();
    private DiscInfo? _disc;
    private string? _photoPath;
    private CancellationTokenSource? _operation;
    private readonly ObservableCollection<TrackMetadata> _tracks = [];

    public MainWindow()
    {
        InitializeComponent();
        TracksGrid.ItemsSource = _tracks;
        foreach (var preset in AiProviders.All)
            ProviderCombo.Items.Add(new ComboBoxItem { Content = preset.Name, Tag = preset });
    }

    private AiProviderPreset SelectedPreset => (ProviderCombo.SelectedItem as ComboBoxItem)?.Tag as AiProviderPreset ?? AiProviders.All[0];

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _settings = _settingsStore.Load();
        LoadSettingsControls();
        RefreshDrives();
        ShowRip();
        if (_settingsStore.LoadWarning is { } warning)
            global::System.Windows.MessageBox.Show(warning, "CD Ripper settings", global::System.Windows.MessageBoxButton.OK, global::System.Windows.MessageBoxImage.Warning);
    }

    private void RipNav_Click(object sender, RoutedEventArgs e) => ShowRip();
    private void SettingsNav_Click(object sender, RoutedEventArgs e) { RipView.Visibility = Visibility.Collapsed; SettingsView.Visibility = Visibility.Visible; AboutView.Visibility = Visibility.Collapsed; }
    private void AboutNav_Click(object sender, RoutedEventArgs e) { RipView.Visibility = Visibility.Collapsed; SettingsView.Visibility = Visibility.Collapsed; AboutView.Visibility = Visibility.Visible; }
    private void ShowRip() { RipView.Visibility = Visibility.Visible; SettingsView.Visibility = Visibility.Collapsed; AboutView.Visibility = Visibility.Collapsed; }

    private void ChoosePhoto_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose a CD cover photo", Filter = "Image files|*.jpg;*.jpeg;*.png;*.webp;*.gif;*.heic;*.heif|All files|*.*" };
        if (dialog.ShowDialog() != true) return;
        SetPhoto(dialog.FileName);
    }

    private void SetPhoto(string path)
    {
        _photoPath = path;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            CoverPreview.Source = image;
            CoverPlaceholder.Visibility = Visibility.Collapsed;
        }
        catch (Exception)
        {
            // Preview not possible (e.g. HEIC without codec); the AI can still receive the file.
            CoverPreview.Source = null;
            CoverPlaceholder.Visibility = Visibility.Visible;
        }
        PhotoPathText.Text = path;
        AiStatusText.Text = "Photo ready. Click Analyze with AI.";
    }

    private void OpenCamera_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("microsoft.windows.camera:") { UseShellExecute = true });
            AiStatusText.Text = "Take and save the photo in Camera, then return here and choose it.";
        }
        catch (Exception ex) { ShowError("Windows Camera could not be opened", ex); }
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_photoPath))
        {
            global::System.Windows.MessageBox.Show("Choose or take a cover photo first.", "Cover photo", global::System.Windows.MessageBoxButton.OK, global::System.Windows.MessageBoxImage.Information);
            return;
        }
        try
        {
            SetBusy(true);
            _operation = new();
            AiStatusText.Text = $"Reading the cover with {AiProviders.Find(_settings.AiProvider).Name}…";
            _aiMetadata = await _ai.AnalyzeAsync(_photoPath, _settings, _operation.Token);
            AiStatusText.Text = $"AI found: {TextOr(_aiMetadata.Artist, "unknown artist")} — {TextOr(_aiMetadata.Album, "unknown album")}. You can insert the CD now.";
            ApplyMergedMetadata();
        }
        catch (OperationCanceledException) { AiStatusText.Text = "AI analysis cancelled."; }
        catch (Exception ex) { ShowError("AI cover analysis failed", ex); AiStatusText.Text = "Analysis failed. Check Settings (use Test connection) and try again."; }
        finally { SetBusy(false); }
    }

    private void RefreshDrives_Click(object sender, RoutedEventArgs e) => RefreshDrives();

    private void RefreshDrives()
    {
        var previous = DriveCombo.SelectedItem as string;
        DriveCombo.ItemsSource = _cd.GetDrives();
        if (previous is not null && DriveCombo.Items.Contains(previous)) DriveCombo.SelectedItem = previous;
        else if (DriveCombo.Items.Count > 0) DriveCombo.SelectedIndex = 0;
        DiscStatusText.Text = DriveCombo.Items.Count == 0 ? "No optical drive detected." : "Choose the drive after inserting the audio CD.";
    }

    private async void ReadDisc_Click(object sender, RoutedEventArgs e)
    {
        if (DriveCombo.SelectedItem is not string drive)
        {
            global::System.Windows.MessageBox.Show("Connect an optical drive and click Refresh drives.", "CD drive", global::System.Windows.MessageBoxButton.OK, global::System.Windows.MessageBoxImage.Information);
            return;
        }
        try
        {
            SetBusy(true);
            _operation = new();
            DiscStatusText.Text = "Reading the disc table of contents…";
            _disc = await Task.Run(() => _cd.ReadDisc(drive), _operation.Token);
            DiscStatusText.Text = $"Found {_disc.Tracks.Count} audio tracks ({_disc.Tracks.Sum(x => x.SectorCount) / 75 / 60} min). Looking for an official release…";
            _officialMetadata = await _musicBrainz.FindAsync(_disc, _aiMetadata, _settings, _operation.Token);
            if (_officialMetadata is not null)
            {
                var coverFolder = Path.Combine(Path.GetTempPath(), "CD Ripper", "covers");
                var cover = await _musicBrainz.DownloadCoverAsync(_officialMetadata.ReleaseId, Path.Combine(coverFolder, $"{_officialMetadata.ReleaseId}.jpg"), _settings, _operation.Token);
                if (cover is not null)
                {
                    _officialMetadata.CoverPath = cover;
                    if (string.IsNullOrWhiteSpace(_photoPath)) SetPhoto(cover);
                }
                DiscStatusText.Text = $"Official match: {_officialMetadata.Artist} — {_officialMetadata.Album}. Review before ripping.";
            }
            else DiscStatusText.Text = "No confident official match. AI metadata (if any) is ready for your review.";
            ApplyMergedMetadata();
        }
        catch (OperationCanceledException) { DiscStatusText.Text = "Disc read cancelled."; }
        catch (Exception ex) { ShowError("Could not read or match the disc", ex); DiscStatusText.Text = "Disc read failed. Check the disc and drive, then retry."; }
        finally { SetBusy(false); }
    }

    private void ApplyMergedMetadata()
    {
        var count = _disc?.Tracks.Count ?? Math.Max(_aiMetadata?.Tracks.Count ?? 0, _officialMetadata?.Tracks.Count ?? 0);
        _current = MetadataMerger.Merge(_officialMetadata, _aiMetadata, count);
        if (string.IsNullOrWhiteSpace(_current.CoverPath) && !string.IsNullOrWhiteSpace(_photoPath)) _current.CoverPath = _photoPath;
        ArtistBox.Text = _current.Artist;
        AlbumBox.Text = _current.Album;
        DateBox.Text = _current.Date;
        LabelBox.Text = _current.Label;
        CatalogBox.Text = _current.CatalogNumber;
        BarcodeBox.Text = _current.Barcode;
        _tracks.Clear();
        foreach (var track in _current.Tracks)
        {
            if (_disc is not null && track.Number >= 1 && track.Number <= _disc.Tracks.Count)
                track.Duration = _disc.Tracks[track.Number - 1].Duration.ToString(@"mm\:ss");
            _tracks.Add(track);
        }
        MetadataSourceText.Text = string.IsNullOrWhiteSpace(_current.SourceSummary) ? "Waiting for metadata." : $"Source: {_current.SourceSummary}. Every field remains editable.";
    }

    private void ReadMetadataControls()
    {
        _current.Artist = ArtistBox.Text.Trim();
        _current.Album = AlbumBox.Text.Trim();
        _current.Date = DateBox.Text.Trim();
        _current.Label = LabelBox.Text.Trim();
        _current.CatalogNumber = CatalogBox.Text.Trim();
        _current.Barcode = BarcodeBox.Text.Trim();
        _current.Tracks = new(_tracks);
        if (string.IsNullOrWhiteSpace(_current.CoverPath) && !string.IsNullOrWhiteSpace(_photoPath)) _current.CoverPath = _photoPath;
    }

    private async void StartRip_Click(object sender, RoutedEventArgs e)
    {
        if (_disc is null)
        {
            global::System.Windows.MessageBox.Show("Read the inserted audio CD first.", "CD Ripper", global::System.Windows.MessageBoxButton.OK, global::System.Windows.MessageBoxImage.Information);
            return;
        }
        ReadMetadataControls();
        if (string.IsNullOrWhiteSpace(_current.Artist) || string.IsNullOrWhiteSpace(_current.Album))
        {
            global::System.Windows.MessageBox.Show("Artist and album are required. Review the metadata first.", "CD Ripper", global::System.Windows.MessageBoxButton.OK, global::System.Windows.MessageBoxImage.Information);
            return;
        }
        if (_tracks.Count != _disc.Tracks.Count)
        {
            global::System.Windows.MessageBox.Show($"The disc has {_disc.Tracks.Count} tracks but the metadata has {_tracks.Count}. Read the disc again.", "Track count mismatch", global::System.Windows.MessageBoxButton.OK, global::System.Windows.MessageBoxImage.Warning);
            return;
        }

        var progress = new Progress<RipProgress>(p =>
        {
            var overall = ((p.TrackNumber - 1) + p.TrackPercent / 100d) / Math.Max(1, p.TrackCount) * 100d;
            RipProgress.Value = overall;
            RipStatusText.Text = p.Message;
        });
        try
        {
            SetBusy(true);
            _operation = new();
            var token = _operation.Token;
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            var albumFolder = Path.Combine(_settings.LocalStagingFolder, PathSafety.Segment(_current.Artist), PathSafety.Segment(_current.Album) + "-" + stamp);
            var raw = Path.Combine(albumFolder, ".raw");
            Directory.CreateDirectory(albumFolder);
            RipStatusText.Text = "Reading audio from the CD…";
            var waves = await _cd.RipToWaveAsync(_disc, raw, progress, token);
            IReadOnlyList<string> outputFiles;
            if (_settings.OutputFormat.Equals("FLAC", StringComparison.OrdinalIgnoreCase))
            {
                outputFiles = await _flac.EncodeAsync(waves, _current, albumFolder, progress, token);
            }
            else
            {
                var moved = new List<string>();
                foreach (var wave in waves)
                {
                    var destination = Path.Combine(albumFolder, Path.GetFileName(wave));
                    File.Move(wave, destination);
                    moved.Add(destination);
                }
                outputFiles = moved;
            }
            Directory.Delete(raw, true);
            if (File.Exists(_current.CoverPath)) File.Copy(_current.CoverPath, Path.Combine(albumFolder, "cover" + Path.GetExtension(_current.CoverPath)), true);
            await File.WriteAllTextAsync(Path.Combine(albumFolder, "album.json"), JsonSerializer.Serialize(_current, new JsonSerializerOptions { WriteIndented = true }), token);
            RipStatusText.Text = "Exporting the verified album to NFS…";
            var remote = await _nfs.ExportAsync(albumFolder, _current, _settings, progress, token);
            if (!_settings.KeepLocalCopy) Directory.Delete(albumFolder, true);
            RipProgress.Value = 100;
            RipStatusText.Text = $"Complete — {outputFiles.Count} tracks exported to {remote}";
            global::System.Windows.MessageBox.Show($"The album was ripped successfully.{Environment.NewLine}{Environment.NewLine}NFS destination:{Environment.NewLine}{remote}", "CD Ripper complete", global::System.Windows.MessageBoxButton.OK, global::System.Windows.MessageBoxImage.Information);
        }
        catch (OperationCanceledException) { RipStatusText.Text = "Operation cancelled. Partial local staging files were kept for inspection."; }
        catch (Exception ex) { ShowError("The rip did not complete", ex); RipStatusText.Text = "Stopped safely. No incomplete final NFS album was left behind."; }
        finally { SetBusy(false); }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _operation?.Cancel();

    private void LoadSettingsControls()
    {
        SelectProvider(_settings.AiProvider);
        AiUrlBox.Text = _settings.AiBaseUrl;
        AiModelBox.Text = _settings.AiModel;
        ApiKeyBox.Password = _settings.ApiKey;
        NfsServerBox.Text = _settings.NfsServer;
        NfsExportBox.Text = _settings.NfsExport;
        NfsMountBox.Text = _settings.NfsMountPoint;
        NfsOptionsBox.Text = _settings.NfsMountOptions;
        AutoMountBox.IsChecked = _settings.AutoMountNfs;
        StagingBox.Text = _settings.LocalStagingFolder;
        KeepLocalBox.IsChecked = _settings.KeepLocalCopy;
    }

    private void ReadSettingsControls()
    {
        _settings.AiProvider = SelectedPreset.Name;
        _settings.AiBaseUrl = AiUrlBox.Text.Trim();
        _settings.AiModel = AiModelBox.Text.Trim();
        _settings.ApiKey = ApiKeyBox.Password.Trim();
        _settings.NfsServer = NfsServerBox.Text.Trim();
        _settings.NfsExport = NfsExportBox.Text.Trim();
        _settings.NfsMountPoint = NfsMountBox.Text.Trim();
        _settings.NfsMountOptions = NfsOptionsBox.Text.Trim();
        _settings.AutoMountNfs = AutoMountBox.IsChecked == true;
        _settings.LocalStagingFolder = StagingBox.Text.Trim();
        _settings.KeepLocalCopy = KeepLocalBox.IsChecked == true;
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ReadSettingsControls();
            if (string.IsNullOrWhiteSpace(_settings.LocalStagingFolder)) throw new InvalidOperationException("Choose a local staging folder.");
            _settingsStore.Save(_settings);
            SaveSettingsText.Text = "Saved securely.";
        }
        catch (Exception ex) { ShowError("Settings could not be saved", ex); }
    }

    private async void TestAi_Click(object sender, RoutedEventArgs e)
    {
        ReadSettingsControls();
        AiTestText.Text = "Testing…";
        var result = await _ai.TestConnectionAsync(_settings, CancellationToken.None);
        AiTestText.Text = (result.Success ? "✓ " : "✗ ") + result.Message;
        if (result.Models.Count > 0)
        {
            var typed = AiModelBox.Text;
            AiModelBox.ItemsSource = result.Models;
            AiModelBox.Text = typed;
        }
    }

    private void GetKey_Click(object sender, RoutedEventArgs e)
    {
        var url = SelectedPreset.KeyPageUrl;
        if (string.IsNullOrWhiteSpace(url)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { ShowError("The browser could not be opened", ex); }
    }

    private async void TestNfs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ReadSettingsControls();
            NfsTestText.Text = "Testing…";
            var mount = await _nfs.EnsureAvailableAsync(_settings, CancellationToken.None);
            NfsTestText.Text = $"Ready and writable: {mount}";
        }
        catch (Exception ex) { NfsTestText.Text = ex.Message; }
    }

    private void ProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var preset = SelectedPreset;
        UpdateProviderHint(preset);
        if (!IsLoaded) return;
        AiUrlBox.Text = "";
        AiModelBox.ItemsSource = null;
        AiModelBox.Text = preset.SuggestedModel;
        AiTestText.Text = "";
    }

    private void UpdateProviderHint(AiProviderPreset preset)
    {
        ProviderHintText.Text = preset.Hint;
        GetKeyButton.Visibility = string.IsNullOrWhiteSpace(preset.KeyPageUrl) ? Visibility.Collapsed : Visibility.Visible;
        GetKeyButton.Content = preset.RequiresKey ? "Get an API key" : "Download";
        AiUrlBox.ToolTip = preset.DefaultBaseUrl.Length > 0 ? $"Leave blank to use {preset.DefaultBaseUrl}" : "Required for this provider";
    }

    private void SelectProvider(string value)
    {
        var preset = AiProviders.Find(value);
        foreach (var item in ProviderCombo.Items.OfType<ComboBoxItem>())
            if (ReferenceEquals(item.Tag, preset)) { ProviderCombo.SelectedItem = item; return; }
        ProviderCombo.SelectedIndex = 0;
    }

    private void SetBusy(bool busy) { AnalyzeButton.IsEnabled = !busy; ReadDiscButton.IsEnabled = !busy; StartRipButton.IsEnabled = !busy; }
    private static string TextOr(string value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;
    private static void ShowError(string title, Exception ex) => global::System.Windows.MessageBox.Show($"{title}.{Environment.NewLine}{Environment.NewLine}{ex.Message}", "CD Ripper", global::System.Windows.MessageBoxButton.OK, global::System.Windows.MessageBoxImage.Error);
}
