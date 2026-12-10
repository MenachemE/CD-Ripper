using System.Text.Json;
using System.IO;
using CDRipper.Models;

namespace CDRipper.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented=true };
    public string FilePath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CD Ripper", "settings.json");
    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AppSettings();
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new AppSettings();
            settings.ApiKey = DpapiService.Unprotect(settings.ProtectedApiKey); return settings;
        }
        catch { return new AppSettings(); }
    }
    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        settings.ProtectedApiKey = DpapiService.Protect(settings.ApiKey);
        var temp = FilePath + ".tmp"; File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(temp, FilePath, true);
    }
}
