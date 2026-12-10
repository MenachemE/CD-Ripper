using System.Diagnostics;
using CDRipper.Models;
using System.IO;
using System;

namespace CDRipper.Services;

public sealed class FlacEncoderService
{
    public string ExecutablePath => Path.Combine(AppContext.BaseDirectory,"tools","flac.exe");
    public async Task<IReadOnlyList<string>> EncodeAsync(IReadOnlyList<string> waveFiles,AlbumMetadata album,string destination,IProgress<RipProgress>? progress,CancellationToken ct)
    {
        if(!File.Exists(ExecutablePath))throw new FileNotFoundException("The FLAC encoder is missing. Reinstall CD Ripper using the complete installer.",ExecutablePath);Directory.CreateDirectory(destination);var result=new List<string>();
        for(var i=0;i<waveFiles.Count;i++){ct.ThrowIfCancellationRequested();var track=album.Tracks.FirstOrDefault(x=>x.Number==i+1)??new TrackMetadata{Number=i+1,Title=$"Track {i+1:00}",Artist=album.Artist};var output=Path.Combine(destination,$"{i+1:00} - {PathSafety.Segment(track.Title,$"Track {i+1:00}")}.flac");var args=new List<string>{"-8","-f","--silent",$"--tag=TITLE={track.Title}",$"--tag=ARTIST={track.Artist}",$"--tag=ALBUM={album.Album}",$"--tag=ALBUMARTIST={album.Artist}",$"--tag=TRACKNUMBER={i+1}",$"--tag=TRACKTOTAL={waveFiles.Count}"};
            Add(args,"DATE",album.Date);Add(args,"LABEL",album.Label);Add(args,"CATALOGNUMBER",album.CatalogNumber);Add(args,"BARCODE",album.Barcode);if(File.Exists(album.CoverPath))args.Add($"--picture={album.CoverPath}");args.Add($"--output-name={output}");args.Add(waveFiles[i]);
            progress?.Report(new RipProgress(i+1,waveFiles.Count,0,$"Encoding track {i+1:00} to FLAC"));await Run(args,ct);if(!File.Exists(output)||new FileInfo(output).Length==0)throw new IOException($"FLAC did not produce {output}.");result.Add(output);progress?.Report(new RipProgress(i+1,waveFiles.Count,100,$"Encoded track {i+1:00}"));}
        return result;
    }
    private static void Add(List<string> args,string key,string value){if(!string.IsNullOrWhiteSpace(value))args.Add($"--tag={key}={value}");}
    private async Task Run(IEnumerable<string> args,CancellationToken ct){var psi=new ProcessStartInfo(ExecutablePath){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};foreach(var arg in args)psi.ArgumentList.Add(arg);using var process=Process.Start(psi)??throw new InvalidOperationException("Could not start FLAC encoder.");var errorTask=process.StandardError.ReadToEndAsync(ct);await process.WaitForExitAsync(ct);var error=await errorTask;if(process.ExitCode!=0)throw new InvalidOperationException($"FLAC encoding failed: {error.Trim()}");}
}
