using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using CDRipper.Models;
using System.IO;

namespace CDRipper.Services;

public sealed class CdDriveService
{
    private const uint IoctlCdromReadToc=0x00024000, IoctlCdromRawRead=0x0002403E;
    private const uint GenericRead=0x80000000, ShareRead=1, ShareWrite=2, OpenExisting=3;
    private const int RawSectorSize=2352, CookedSectorSize=2048, CddaTrackMode=2;
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)] private static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device,uint code,byte[]? input,int inputSize,byte[] output,int outputSize,out int returned,IntPtr overlapped);

    public IReadOnlyList<string> GetDrives()=>DriveInfo.GetDrives().Where(x=>x.DriveType==DriveType.CDRom).Select(x=>x.Name[..2].ToUpperInvariant()).Order().ToArray();
    public DiscInfo ReadDisc(string drive)
    {
        using var handle=Open(drive);var toc=new byte[804];if(!DeviceIoControl(handle,IoctlCdromReadToc,null,0,toc,toc.Length,out var returned,IntPtr.Zero))throw new Win32Exception(Marshal.GetLastWin32Error(),"Could not read the CD table of contents. Insert an audio CD and close other disc software.");
        if(returned<20)throw new InvalidDataException("The drive returned an incomplete CD table of contents.");var first=toc[2];var last=toc[3];if(last<first)throw new InvalidDataException("This disc has no audio tracks.");
        var points=new List<(int Number,int Lba)>();var count=Math.Min(last-first+2,(returned-4)/8);for(var i=0;i<count;i++){var o=4+i*8;var number=toc[o+2];var minute=toc[o+5];var second=toc[o+6];var frame=toc[o+7];var lba=((minute*60+second)*75+frame)-150;points.Add((number,lba));}
        var lead=points.FirstOrDefault(x=>x.Number==0xAA).Lba;if(lead<=0&&points.Count>last-first+1)lead=points[^1].Lba;var tracks=new List<DiscTrack>();
        for(var n=first;n<=last;n++){var start=points.FirstOrDefault(x=>x.Number==n).Lba;var next=n==last?lead:points.FirstOrDefault(x=>x.Number==n+1).Lba;if(next<=start)throw new InvalidDataException($"Invalid track boundary for track {n}.");tracks.Add(new DiscTrack{Number=n,StartLba=start,EndLba=next});}
        return new DiscInfo{DriveLetter=Normalize(drive),FirstTrack=first,LastTrack=last,LeadOutLba=lead,Tracks=tracks,MusicBrainzDiscId=DiscIdService.Calculate(first,last,lead,tracks)};
    }
    public async Task<IReadOnlyList<string>> RipToWaveAsync(DiscInfo disc,string folder,IProgress<RipProgress>? progress,CancellationToken ct)
    {
        Directory.CreateDirectory(folder);return await Task.Run<IReadOnlyList<string>>(()=>{var files=new List<string>();using var handle=Open(disc.DriveLetter);var trackIndex=0;foreach(var track in disc.Tracks){ct.ThrowIfCancellationRequested();trackIndex++;var path=Path.Combine(folder,$"{track.Number:00}.wav");RipTrack(handle,track,path,trackIndex,disc.Tracks.Count,progress,ct);files.Add(path);}return files;},ct);
    }
    private static void RipTrack(SafeFileHandle handle,DiscTrack track,string path,int index,int count,IProgress<RipProgress>? progress,CancellationToken ct)
    {
        using var output=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None);WriteWaveHeader(output,track.SectorCount*RawSectorSize);var current=track.StartLba;while(current<track.EndLba){ct.ThrowIfCancellationRequested();var sectors=Math.Min(20,track.EndLba-current);var data=ReadSectors(handle,current,sectors);output.Write(data);current+=sectors;var pct=(current-track.StartLba)*100d/track.SectorCount;progress?.Report(new RipProgress(index,count,pct,$"Reading track {track.Number:00}"));}output.Flush(true);
    }
    private static byte[] ReadSectors(SafeFileHandle handle,int lba,int sectors)
    {
        var input=new byte[16];BitConverter.GetBytes((long)lba*CookedSectorSize).CopyTo(input,0);BitConverter.GetBytes(sectors).CopyTo(input,8);BitConverter.GetBytes(CddaTrackMode).CopyTo(input,12);var data=new byte[sectors*RawSectorSize];
        for(var attempt=1;attempt<=4;attempt++){if(DeviceIoControl(handle,IoctlCdromRawRead,input,input.Length,data,data.Length,out var returned,IntPtr.Zero)&&returned==data.Length)return data;Thread.Sleep(100*attempt);}
        throw new Win32Exception(Marshal.GetLastWin32Error(),$"The drive could not read audio sectors at LBA {lba}. Clean the disc and retry.");
    }
    private static SafeFileHandle Open(string drive){var normalized=Normalize(drive);var h=CreateFile($@"\\.\{normalized}",GenericRead,ShareRead|ShareWrite,IntPtr.Zero,OpenExisting,0,IntPtr.Zero);if(h.IsInvalid)throw new Win32Exception(Marshal.GetLastWin32Error(),$"Could not open CD drive {normalized}.");return h;}
    private static string Normalize(string drive){var d=drive.Trim().TrimEnd('\\');if(d.Length<2||d[1]!=':')throw new ArgumentException("Choose a valid CD drive.",nameof(drive));return d[..2].ToUpperInvariant();}
    private static void WriteWaveHeader(Stream s,int dataLength){using var w=new BinaryWriter(s,System.Text.Encoding.ASCII,true);w.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));w.Write(36+dataLength);w.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((short)1);w.Write((short)2);w.Write(44100);w.Write(44100*2*16/8);w.Write((short)(2*16/8));w.Write((short)16);w.Write(System.Text.Encoding.ASCII.GetBytes("data"));w.Write(dataLength);}
}
