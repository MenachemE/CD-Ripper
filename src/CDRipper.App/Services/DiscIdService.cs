using System.Security.Cryptography;
using System.Text;
using CDRipper.Models;

namespace CDRipper.Services;

public static class DiscIdService
{
    public static string Calculate(byte firstTrack, byte lastTrack, int leadOutLba, IReadOnlyList<DiscTrack> tracks)
    {
        var b=new StringBuilder();b.Append(firstTrack.ToString("X2")).Append(lastTrack.ToString("X2")).Append((leadOutLba+150).ToString("X8"));
        for(var i=1;i<=99;i++){var t=tracks.FirstOrDefault(x=>x.Number==i);b.Append((t is null?0:t.StartLba+150).ToString("X8"));}
        var hash=SHA1.HashData(Encoding.ASCII.GetBytes(b.ToString()));return Convert.ToBase64String(hash).Replace('+','.').Replace('/','_').Replace('=','-');
    }
}
