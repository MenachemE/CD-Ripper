using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using CDRipper.Models;
using CDRipper.Services;
using CDRipper.ViewModels;

namespace CDRipper;

public sealed partial class MainWindow : Window
{
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp", ".heic", ".heif", ".bmp", ".gif", ".tif", ".tiff"];

    private readonly AiMetadataService _ai = new();
    private IReadOnlyList<string> _models = [];
    private bool _loading;

    public MainViewModel ViewModel { get; } = new();

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        SystemBackdrop = new MicaBackdrop();
        AppWindow.Resize(new SizeInt32(1280, 900));
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(icon)) AppWindow.SetIcon(icon);

        foreach (var preset in AiProviders.All) ProviderCombo.Items.Add(preset.Name);
        foreach (var format in OutputFormats.All) FormatCombo.Items.Add(format);
        DestinationCombo.Items.Add("Nowhere (keep in the staging folder)");
        DestinationCombo.Items.Add("A folder or network share (SMB)");
        DestinationCombo.Items.Add("An NFS share");

        VersionText.Text = $"Version {UpdateChecker.CurrentVersion.ToString(3)}";
        ViewModel.Notify += (title, message, severity) => Show(Notice, title, message, severity);
    }

    private async void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        Nav.SelectedItem = RipNavItem;
        await ViewModel.LoadAsync();
        LoadSettingsControls();
    }

    // ---- Navigation -----------------------------------------------------

    private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var tag = args.IsSettingsSelected ? "settings" : (args.SelectedItem as NavigationViewItem)?.Tag as string ?? "rip";
        RipPage.Visibility = tag == "rip" ? Visibility.Visible : Visibility.Collapsed;
        SettingsPage.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;
        AboutPage.Visibility = tag == "about" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => Nav.SelectedItem = Nav.SettingsItem;

    // ---- Rip page -------------------------------------------------------

    private async void ChoosePhotos_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker { ViewMode = PickerViewMode.Thumbnail, SuggestedStartLocation = PickerLocationId.PicturesLibrary };
        foreach (var ext in ImageExtensions) picker.FileTypeFilter.Add(ext);
        InitializePicker(picker);
        var files = await picker.PickMultipleFilesAsync();
        if (files is { Count: > 0 }) await ViewModel.SetPhotosAsync(files.Select(f => f.Path).ToList());
    }

    private async void OpenCamera_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri("microsoft.windows.camera:"));
            Show(Notice, "Camera", "Take the photo in the Camera app, then drop it on the cover area or use Choose photos.", InfoBarSeverity.Informational);
        }
        catch (Exception ex)
        {
            Show(Notice, "Camera", ex.Message, InfoBarSeverity.Error);
        }
    }

    private void Cover_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = "Use as cover photo";
        }
    }

    private async void Cover_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        var paths = items.OfType<StorageFile>()
            .Where(f => ImageExtensions.Contains(Path.GetExtension(f.Path).ToLowerInvariant()))
            .Select(f => f.Path)
            .ToList();
        if (paths.Count > 0) await ViewModel.SetPhotosAsync(paths);
    }

    private async void Analyze_Click(object sender, RoutedEventArgs e) => await ViewModel.AnalyzeAsync();
    private void RefreshDrives_Click(object sender, RoutedEventArgs e) => ViewModel.RefreshDrives();
    private async void ReadDisc_Click(object sender, RoutedEventArgs e) => await ViewModel.ReadDiscAsync();
    private async void Rip_Click(object sender, RoutedEventArgs e) => await ViewModel.RipAsync();
    private void Cancel_Click(object sender, RoutedEventArgs e) => ViewModel.Cancel();

    // ---- Settings page --------------------------------------------------

    private void LoadSettingsControls()
    {
        _loading = true;
        var s = ViewModel.Settings;
        ProviderCombo.SelectedItem = AiProviders.Find(s.AiProvider).Name;
        UpdateProviderHint();
        ApiKeyBox.Password = s.ApiKey;
        ModelBox.Text = s.AiModel;
        BaseUrlBox.Text = s.AiBaseUrl;

        SecureModeToggle.IsOn = s.SecureMode;
        C2Toggle.IsOn = s.UseC2;
        VerifyArToggle.IsOn = s.VerifyAccurateRip;
        ReadOffsetBox.Value = s.DriveReadOffset;
        if (!string.IsNullOrWhiteSpace(s.OffsetDriveModel))
            OffsetStatusText.Text = $"Offset {s.DriveReadOffset:+0;-0;0} is set for {s.OffsetDriveModel}.";
        HiddenTrackToggle.IsOn = s.RipHiddenTrack;
        FormatCombo.SelectedItem = EncoderService.NormalizeFormat(s.OutputFormat);
        Mp3PathBox.Text = s.Mp3EncoderPath;
        OpusPathBox.Text = s.OpusEncoderPath;
        TemplateBox.Text = s.FileNameTemplate;
        StagingBox.Text = s.LocalStagingFolder;

        DestinationCombo.SelectedIndex = Math.Max(0, DestinationKinds.All.ToList().IndexOf(s.DestinationKind));
        DestinationFolderBox.Text = s.DestinationFolder;
        NfsServerBox.Text = s.NfsServer;
        NfsExportBox.Text = s.NfsExport;
        NfsMountBox.Text = s.NfsMountPoint;
        NfsOptionsBox.Text = s.NfsMountOptions;
        AutoMountToggle.IsOn = s.AutoMountNfs;
        KeepLocalToggle.IsOn = s.KeepLocalCopy;

        ContactEmailBox.Text = s.ContactEmail;
        UpdatesToggle.IsOn = s.CheckForUpdates;
        UpdateFormatPanels();
        UpdateDestinationPanels();
        UpdateTemplatePreview();
        _loading = false;
    }

    /// <summary>Copies the form into a new settings object. Throws InvalidOperationException with a friendly message on bad input.</summary>
    private AppSettings ReadSettingsControls()
    {
        var current = ViewModel.Settings;
        var offset = double.IsNaN(ReadOffsetBox.Value) ? 0 : ReadOffsetBox.Value;
        if (offset < -3000 || offset > 3000 || offset != Math.Round(offset))
            throw new InvalidOperationException("The drive read offset must be a whole number between -3000 and 3000.");
        if (string.IsNullOrWhiteSpace(StagingBox.Text))
            throw new InvalidOperationException("Choose a local staging folder.");

        return new AppSettings
        {
            SettingsVersion = AppSettings.CurrentVersion,
            AiProvider = ProviderCombo.SelectedItem as string ?? AiProviders.All[0].Name,
            ApiKey = ApiKeyBox.Password.Trim(),
            AiModel = ModelBox.Text.Trim(),
            AiBaseUrl = BaseUrlBox.Text.Trim(),
            AiTimeoutSeconds = current.AiTimeoutSeconds,
            MusicBrainzBaseUrl = current.MusicBrainzBaseUrl,
            CoverArtBaseUrl = current.CoverArtBaseUrl,
            ContactEmail = ContactEmailBox.Text.Trim(),
            SecureMode = SecureModeToggle.IsOn,
            UseC2 = C2Toggle.IsOn,
            VerifyAccurateRip = VerifyArToggle.IsOn,
            DriveReadOffset = (int)offset,
            // A hand-edited offset no longer belongs to the detected drive.
            OffsetDriveModel = (int)offset == current.DriveReadOffset ? current.OffsetDriveModel : "",
            RipHiddenTrack = HiddenTrackToggle.IsOn,
            BatchMode = current.BatchMode,
            OutputFormat = FormatCombo.SelectedItem as string ?? OutputFormats.Flac,
            Mp3EncoderPath = Mp3PathBox.Text.Trim(),
            OpusEncoderPath = OpusPathBox.Text.Trim(),
            FileNameTemplate = string.IsNullOrWhiteSpace(TemplateBox.Text) ? FileNamer.DefaultTemplate : TemplateBox.Text.Trim(),
            LocalStagingFolder = StagingBox.Text.Trim(),
            DestinationKind = DestinationKinds.All[Math.Clamp(DestinationCombo.SelectedIndex, 0, DestinationKinds.All.Count - 1)],
            DestinationFolder = DestinationFolderBox.Text.Trim(),
            NfsServer = NfsServerBox.Text.Trim(),
            NfsExport = NfsExportBox.Text.Trim(),
            NfsMountPoint = NfsMountBox.Text.Trim(),
            NfsMountOptions = NfsOptionsBox.Text.Trim(),
            AutoMountNfs = AutoMountToggle.IsOn,
            KeepLocalCopy = KeepLocalToggle.IsOn,
            CheckForUpdates = UpdatesToggle.IsOn,
        };
    }

    private void SaveSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            ViewModel.SaveSettings(ReadSettingsControls());
            SaveStatusText.Text = $"Saved at {DateTime.Now:t}.";
            SettingsNotice.IsOpen = false;
        }
        catch (Exception ex)
        {
            Show(SettingsNotice, "Settings not saved", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void DetectOffset_Click(object sender, RoutedEventArgs e)
    {
        DetectOffsetButton.IsEnabled = false;
        try
        {
            var progress = new System.Progress<string>(text => OffsetStatusText.Text = text);
            var result = await ViewModel.DetectOffsetAsync(progress);
            if (result is null) return;
            OffsetStatusText.Text = result.Message;
            if (result.Found)
            {
                ReadOffsetBox.Value = result.Offset;
                Show(SettingsNotice, "Drive offset detected",
                    $"{result.DriveModel}: {result.Offset:+0;-0;0} samples. It has been saved.", InfoBarSeverity.Success);
            }
        }
        finally
        {
            DetectOffsetButton.IsEnabled = true;
        }
    }

    private void ProviderCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateProviderHint();
        if (_loading) return;
        var preset = AiProviders.Find(ProviderCombo.SelectedItem as string);
        BaseUrlBox.Text = "";
        ModelBox.Text = preset.SuggestedModel;
        _models = [];
        AiTestText.Text = "";
    }

    private void UpdateProviderHint()
    {
        var preset = AiProviders.Find(ProviderCombo.SelectedItem as string);
        ProviderHint.Text = preset.Hint;
        GetKeyButton.Visibility = string.IsNullOrWhiteSpace(preset.KeyPageUrl) ? Visibility.Collapsed : Visibility.Visible;
        GetKeyButton.Content = preset.RequiresKey ? "Get an API key" : "Download";
        ApiKeyBox.PlaceholderText = preset.RequiresKey ? "Required" : "Not needed for this provider";
        BaseUrlBox.PlaceholderText = preset.DefaultBaseUrl.Length > 0 ? preset.DefaultBaseUrl : "Required for this provider";
    }

    private async void TestAi_Click(object sender, RoutedEventArgs e)
    {
        AppSettings settings;
        try { settings = ReadSettingsControls(); }
        catch (Exception ex) { AiTestText.Text = "✗ " + ex.Message; return; }
        AiTestText.Text = "Testing…";
        var result = await _ai.TestConnectionAsync(settings, CancellationToken.None);
        AiTestText.Text = (result.Success ? "✓ " : "✗ ") + result.Message;
        if (result.Models.Count > 0)
        {
            _models = result.Models;
            ModelBox.ItemsSource = _models;
        }
    }

    private void ModelBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        var text = sender.Text.Trim();
        sender.ItemsSource = text.Length == 0 ? _models : _models.Where(m => m.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void ModelBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
        => sender.Text = args.SelectedItem as string ?? sender.Text;

    private void GetKey_Click(object sender, RoutedEventArgs e)
    {
        var url = AiProviders.Find(ProviderCombo.SelectedItem as string).KeyPageUrl;
        if (string.IsNullOrWhiteSpace(url)) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Show(SettingsNotice, "Browser", ex.Message, InfoBarSeverity.Error); }
    }

    private void FormatCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateFormatPanels();
        UpdateTemplatePreview();
    }

    private void UpdateFormatPanels()
    {
        var format = FormatCombo.SelectedItem as string;
        Mp3Panel.Visibility = format == OutputFormats.Mp3 ? Visibility.Visible : Visibility.Collapsed;
        OpusPanel.Visibility = format == OutputFormats.Opus ? Visibility.Visible : Visibility.Collapsed;
    }

    private void DestinationCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateDestinationPanels();

    private void UpdateDestinationPanels()
    {
        var kind = DestinationKinds.All[Math.Clamp(DestinationCombo.SelectedIndex, 0, DestinationKinds.All.Count - 1)];
        FolderPanel.Visibility = kind == DestinationKinds.Folder ? Visibility.Visible : Visibility.Collapsed;
        NfsPanel.Visibility = kind == DestinationKinds.Nfs ? Visibility.Visible : Visibility.Collapsed;
        KeepLocalToggle.Visibility = kind == DestinationKinds.None ? Visibility.Collapsed : Visibility.Visible;
    }

    private void TemplateBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateTemplatePreview();

    private void UpdateTemplatePreview()
    {
        var album = new AlbumMetadata { Artist = "Miles Davis", Album = "Kind of Blue", Date = "1959-08-17" };
        var track = new TrackMetadata { Number = 3, Title = "Blue in Green" };
        var format = FormatCombo.SelectedItem as string ?? OutputFormats.Flac;
        TemplatePreview.Text = "Example: " + FileNamer.Format(TemplateBox.Text, album, track, 5) + EncoderService.Extension(format);
    }

    private async void TestDestination_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var settings = ReadSettingsControls();
            if (settings.DestinationKind == DestinationKinds.None)
            {
                DestinationTestText.Text = "No destination selected; albums stay in the staging folder.";
                return;
            }
            DestinationTestText.Text = "Testing…";
            var root = await new ExportService().EnsureAvailableAsync(settings, CancellationToken.None);
            DestinationTestText.Text = $"✓ Ready and writable: {root}";
        }
        catch (Exception ex)
        {
            DestinationTestText.Text = "✗ " + ex.Message;
        }
    }

    private async void BrowseStaging_Click(object sender, RoutedEventArgs e) => await PickFolderInto(StagingBox);
    private async void BrowseDestination_Click(object sender, RoutedEventArgs e) => await PickFolderInto(DestinationFolderBox);
    private async void BrowseMp3_Click(object sender, RoutedEventArgs e) => await PickExeInto(Mp3PathBox);
    private async void BrowseOpus_Click(object sender, RoutedEventArgs e) => await PickExeInto(OpusPathBox);

    private async Task PickFolderInto(TextBox target)
    {
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.MusicLibrary };
        picker.FileTypeFilter.Add("*");
        InitializePicker(picker);
        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null) target.Text = folder.Path;
    }

    private async Task PickExeInto(TextBox target)
    {
        var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.Downloads };
        picker.FileTypeFilter.Add(".exe");
        InitializePicker(picker);
        var file = await picker.PickSingleFileAsync();
        if (file is not null) target.Text = file.Path;
    }

    // ---- About ----------------------------------------------------------

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
    {
        var update = await UpdateChecker.CheckAsync(CancellationToken.None);
        if (update is null)
            Show(AboutNotice, "Up to date", $"You have the latest version ({UpdateChecker.CurrentVersion.ToString(3)}).", InfoBarSeverity.Success);
        else
            Show(AboutNotice, "Update available", $"Version {update.Latest} is available: {update.Url}", InfoBarSeverity.Informational);
    }

    // ---- Helpers --------------------------------------------------------

    private void InitializePicker(object picker)
        => WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));

    private static void Show(InfoBar bar, string title, string message, InfoBarSeverity severity)
    {
        bar.Title = title;
        bar.Message = message;
        bar.Severity = severity;
        bar.IsOpen = true;
    }
}
