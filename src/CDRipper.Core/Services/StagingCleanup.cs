namespace CDRipper.Services;

/// <summary>Removes temporary WAV folders left behind by a crashed or cancelled rip.</summary>
public static class StagingCleanup
{
    public static Task<int> CleanAsync(string? stagingRoot) => Task.Run(() =>
    {
        if (string.IsNullOrWhiteSpace(stagingRoot) || !Directory.Exists(stagingRoot)) return 0;
        var removed = 0;
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(stagingRoot, ".raw", SearchOption.AllDirectories).ToList())
            {
                try { Directory.Delete(dir, true); removed++; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (Exception)
        {
            // Best effort; never block startup.
        }
        return removed;
    });
}
