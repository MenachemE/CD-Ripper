using System.IO;
using System.Text.Json;
using CDRipper.Models;

namespace CDRipper.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CD Ripper", "settings.json");

    /// <summary>Set when Load() had to recover from a problem. The UI should show this to the user.</summary>
    public string? LoadWarning { get; private set; }

    public AppSettings Load()
    {
        LoadWarning = null;
        if (!File.Exists(FilePath)) return new AppSettings();

        AppSettings settings;
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            var backup = BackupCorruptFile();
            LoadWarning = backup is null
                ? "Your settings file could not be read, so defaults were loaded."
                : $"Your settings file could not be read, so defaults were loaded. The old file was saved as {Path.GetFileName(backup)}.";
            return new AppSettings();
        }

        try
        {
            settings.ApiKey = DpapiService.Unprotect(settings.ProtectedApiKey);
        }
        catch (Exception)
        {
            // Keep every other setting; only the key is unusable (e.g. settings copied from another Windows account).
            settings.ApiKey = "";
            LoadWarning = "Your saved AI API key could not be decrypted on this Windows account. Please enter it again in Settings.";
        }

        return settings;
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        settings.ProtectedApiKey = DpapiService.Protect(settings.ApiKey);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, FilePath, overwrite: true);
    }

    private string? BackupCorruptFile()
    {
        try
        {
            var backup = Path.Combine(Path.GetDirectoryName(FilePath)!,
                $"settings.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            File.Copy(FilePath, backup, overwrite: false);
            return backup;
        }
        catch
        {
            return null;
        }
    }
}
