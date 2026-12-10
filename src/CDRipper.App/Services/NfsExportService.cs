using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Security.Cryptography;
using CDRipper.Models;

namespace CDRipper.Services;

public sealed class NfsExportService
{
    public async Task<string> EnsureAvailableAsync(AppSettings settings,CancellationToken ct)
    {
        var mount=settings.NfsMountPoint.Trim();if(string.IsNullOrWhiteSpace(mount))throw new InvalidOperationException("Enter an NFS mount point in Settings.");
        if(Directory.Exists(mount)){await VerifyWrite(mount,ct);return mount;}
        if(!settings.AutoMountNfs)throw new DirectoryNotFoundException($"The NFS mount point '{mount}' is not available. Mount it or enable automatic mounting in Settings.");
        if(string.IsNullOrWhiteSpace(settings.NfsServer)||string.IsNullOrWhiteSpace(settings.NfsExport))throw new InvalidOperationException("Enter the NFS server and export path in Settings.");
        var mountExe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"mount.exe");if(!File.Exists(mountExe))throw new InvalidOperationException("Windows Client for NFS is not enabled. Open PowerShell as Administrator and run: Enable-WindowsOptionalFeature -Online -FeatureName ServicesForNFS-ClientOnly -All");
        var source=$"{settings.NfsServer}:{settings.NfsExport}";var device=mount.TrimEnd('\\');var psi=new ProcessStartInfo(mountExe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};if(!string.IsNullOrWhiteSpace(settings.NfsMountOptions)){psi.ArgumentList.Add("-o");psi.ArgumentList.Add(settings.NfsMountOptions);}psi.ArgumentList.Add(source);psi.ArgumentList.Add(device);
        using var p=Process.Start(psi)??throw new InvalidOperationException("Could not start the Windows NFS mount command.");var stdout=p.StandardOutput.ReadToEndAsync(ct);var stderr=p.StandardError.ReadToEndAsync(ct);await p.WaitForExitAsync(ct);if(p.ExitCode!=0)throw new InvalidOperationException($"NFS mount failed: {(await stderr).Trim()} {(await stdout).Trim()}");
        if(!Directory.Exists(mount))throw new DirectoryNotFoundException($"NFS mount completed but '{mount}' is unavailable.");await VerifyWrite(mount,ct);return mount;
    }
    public async Task<string> ExportAsync(string localAlbum,AlbumMetadata album,AppSettings settings,IProgress<RipProgress>? progress,CancellationToken ct)
    {
        var mount=await EnsureAvailableAsync(settings,ct);var artist=PathSafety.Segment(album.Artist,"Unknown Artist");var title=PathSafety.Segment(album.Album,"Unknown Album");var artistDir=Path.Combine(mount,artist);var final=Path.Combine(artistDir,title);if(Directory.Exists(final))throw new IOException($"The destination already exists and will not be overwritten: {final}");Directory.CreateDirectory(artistDir);var partial=Path.Combine(artistDir,$".{title}.partial-{Guid.NewGuid():N}");Directory.CreateDirectory(partial);
        try{var files=Directory.GetFiles(localAlbum,"*",SearchOption.AllDirectories);for(var i=0;i<files.Length;i++){ct.ThrowIfCancellationRequested();var relative=Path.GetRelativePath(localAlbum,files[i]);var dest=Path.Combine(partial,relative);Directory.CreateDirectory(Path.GetDirectoryName(dest)!);await CopyAndVerify(files[i],dest,ct);progress?.Report(new RipProgress(i+1,files.Length,100,$"Copied {relative} to NFS"));}Directory.Move(partial,final);return final;}catch{try{if(Directory.Exists(partial))Directory.Delete(partial,true);}catch{}throw;}
    }
    private static async Task VerifyWrite(string mount,CancellationToken ct){var test=Path.Combine(mount,$".cd-ripper-write-test-{Guid.NewGuid():N}");try{await File.WriteAllTextAsync(test,"test",ct);}catch(Exception ex){throw new UnauthorizedAccessException($"The NFS location is not writable: {mount}",ex);}finally{try{File.Delete(test);}catch{}}}
    private static async Task CopyAndVerify(string source,string destination,CancellationToken ct){await using(var from=File.OpenRead(source))await using(var to=File.Create(destination))await from.CopyToAsync(to,1024*1024,ct);var a=new FileInfo(source);var b=new FileInfo(destination);if(a.Length!=b.Length)throw new IOException($"NFS verification failed for {a.Name}: file sizes differ.");using var sha=SHA256.Create();await using var sf=File.OpenRead(source);var sh=await sha.ComputeHashAsync(sf,ct);await using var df=File.OpenRead(destination);var dh=await sha.ComputeHashAsync(df,ct);if(!sh.SequenceEqual(dh))throw new IOException($"NFS verification failed for {a.Name}: checksums differ.");}
}
