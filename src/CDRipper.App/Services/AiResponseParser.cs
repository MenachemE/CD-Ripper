using System;
using System.Text.Json;
using CDRipper.Models;

namespace CDRipper.Services;

public static class AiResponseParser
{
    public static AlbumMetadata Parse(string response)
    {
        var json = ExtractJson(response); using var doc = JsonDocument.Parse(json); var root=doc.RootElement;
        string S(string name) => root.TryGetProperty(name, out var e) && e.ValueKind==JsonValueKind.String ? e.GetString()??"" : "";
        var album = new AlbumMetadata { Artist=S("artist"), Album=S("album"), Date=S("date"), Label=S("label"), CatalogNumber=S("catalogNumber"), Barcode=S("barcode"), OtherText=S("otherText") };
        if (root.TryGetProperty("tracks", out var tracks) && tracks.ValueKind==JsonValueKind.Array)
        {
            var fallback=1; foreach (var t in tracks.EnumerateArray())
            {
                var number=t.TryGetProperty("number",out var n)&&n.TryGetInt32(out var parsed)?parsed:fallback;
                string P(string name)=>t.TryGetProperty(name,out var e)&&e.ValueKind==JsonValueKind.String?e.GetString()??"":"";
                album.Tracks.Add(new TrackMetadata { Number=number, Title=P("title"), Artist=P("artist") }); fallback++;
            }
        }
        return album;
    }
    internal static string ExtractJson(string text)
    {
        var trimmed=text.Trim(); if (trimmed.StartsWith("```")) { var first=trimmed.IndexOf('\n'); var last=trimmed.LastIndexOf("```",StringComparison.Ordinal); if(first>=0&&last>first) trimmed=trimmed[(first+1)..last].Trim(); }
        var start=trimmed.IndexOf('{'); var end=trimmed.LastIndexOf('}'); if(start<0||end<=start) throw new FormatException("The AI did not return a JSON object."); return trimmed[start..(end+1)];
    }
}
