using System.Text.Json;
using CDRipper.Models;

namespace CDRipper.Services;

/// <summary>Reads the JSON album description returned by a vision model, tolerating code fences and chatter.</summary>
public static class AiResponseParser
{
    public static AlbumMetadata Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new AiServiceException("The AI service returned an empty answer.");
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) throw new AiServiceException("The AI answer did not contain album information. Try again or choose a different model.");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text[start..(end + 1)], new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            throw new AiServiceException("The AI answer was not valid JSON. Try again or choose a different model.");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new AiServiceException("The AI answer was not in the expected format.");
            var album = new AlbumMetadata
            {
                Artist = Str(root, "artist"),
                Album = Str(root, "album"),
                Date = Str(root, "date"),
                Label = Str(root, "label"),
                CatalogNumber = Str(root, "catalogNumber"),
                Barcode = Str(root, "barcode"),
                OtherText = Str(root, "otherText"),
                SourceSummary = "AI cover reading",
            };

            if (TryGet(root, "tracks", out var tracks) && tracks.ValueKind == JsonValueKind.Array)
            {
                var position = 0;
                var seen = new HashSet<int>();
                var list = new List<TrackMetadata>();
                foreach (var item in tracks.EnumerateArray())
                {
                    position++;
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var number = ReadNumber(item, "number") ?? position;
                    if (number < 1 || !seen.Add(number)) continue;
                    list.Add(new TrackMetadata { Number = number, Title = Str(item, "title"), Artist = Str(item, "artist") });
                }
                foreach (var track in list.OrderBy(t => t.Number)) album.Tracks.Add(track);
            }
            return album;
        }
    }

    private static int? ReadNumber(JsonElement element, string name)
    {
        if (!TryGet(element, name, out var value)) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n)) return n;
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out var s)) return s;
        return null;
    }

    private static string Str(JsonElement element, string name)
    {
        if (!TryGet(element, name, out var value)) return "";
        return value.ValueKind switch
        {
            JsonValueKind.String => (value.GetString() ?? "").Trim(),
            JsonValueKind.Number => value.GetRawText(),
            _ => "",
        };
    }

    private static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }
}
