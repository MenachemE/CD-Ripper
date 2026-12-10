using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CDRipper.Models;
using System.Net.Http;
using System.IO;
using System.Threading.Tasks;

namespace CDRipper.Services;

public sealed class AiMetadataService
{
    private const string Prompt = """
You are reading a photograph of an audio CD cover/booklet. Return ONLY one JSON object, no commentary or markdown, with this exact shape:
{"artist":"","album":"","date":"","label":"","catalogNumber":"","barcode":"","otherText":"","tracks":[{"number":1,"title":"","artist":""}]}
Transcribe only evidence visible in the image. Do not invent tracks, label, dates, catalog numbers or barcodes. Use empty strings and an empty tracks array when unknown. Keep original spelling and ordering.
""";
    public async Task<AlbumMetadata> AnalyzeAsync(string imagePath, AppSettings settings, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(settings.ApiKey)) throw new InvalidOperationException("Enter an AI API key in Settings first.");
        if (!File.Exists(imagePath)) throw new FileNotFoundException("The selected cover photo no longer exists.", imagePath);
        var bytes=await File.ReadAllBytesAsync(imagePath,ct); var media=GetMediaType(imagePath); var base64=Convert.ToBase64String(bytes);
        using var client=new HttpClient { Timeout=TimeSpan.FromSeconds(Math.Clamp(settings.AiTimeoutSeconds,15,300)) };
        var provider=settings.AiProvider.Trim().ToLowerInvariant(); string responseText;
        if (provider.Contains("anthropic")) responseText=await Anthropic(client,base64,media,settings,ct);
        else if (provider.Contains("gemini")) responseText=await Gemini(client,base64,media,settings,ct);
        else responseText=await OpenAi(client,base64,media,settings,ct);
        return AiResponseParser.Parse(responseText);
    }
    private static async Task<string> OpenAi(HttpClient client,string image,string media,AppSettings s,CancellationToken ct)
    {
        client.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",s.ApiKey);
        var payload=new { model=s.AiModel, temperature=0, response_format=new { type="json_object" }, messages=new[]{new { role="user", content=new object[]{new { type="text", text=Prompt },new { type="image_url", image_url=new { url=$"data:{media};base64,{image}" } }} }} };
        var root=await Post(client,$"{s.AiBaseUrl.TrimEnd('/')}/chat/completions",payload,ct);
        return root.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString()??"";
    }
    private static async Task<string> Anthropic(HttpClient client,string image,string media,AppSettings s,CancellationToken ct)
    {
        client.DefaultRequestHeaders.Add("x-api-key",s.ApiKey); client.DefaultRequestHeaders.Add("anthropic-version","2023-06-01");
        var payload=new { model=s.AiModel,max_tokens=2048,temperature=0,messages=new[]{new { role="user",content=new object[]{new { type="image",source=new { type="base64",media_type=media,data=image }},new { type="text",text=Prompt }}}}};
        var root=await Post(client,$"{s.AiBaseUrl.TrimEnd('/')}/v1/messages",payload,ct);
        return root.GetProperty("content").EnumerateArray().First(x=>x.GetProperty("type").GetString()=="text").GetProperty("text").GetString()??"";
    }
    private static async Task<string> Gemini(HttpClient client,string image,string media,AppSettings s,CancellationToken ct)
    {
        var baseUrl=string.IsNullOrWhiteSpace(s.AiBaseUrl)?"https://generativelanguage.googleapis.com/v1beta":s.AiBaseUrl.TrimEnd('/');
        var model=Uri.EscapeDataString(s.AiModel); var url=$"{baseUrl}/models/{model}:generateContent?key={Uri.EscapeDataString(s.ApiKey)}";
        var payload=new { generationConfig=new { temperature=0,responseMimeType="application/json" },contents=new[]{new { role="user",parts=new object[]{new { text=Prompt },new { inline_data=new { mime_type=media,data=image }}}}}};
        var root=await Post(client,url,payload,ct);
        return root.GetProperty("candidates")[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString()??"";
    }
    private static async Task<JsonElement> Post(HttpClient client,string url,object payload,CancellationToken ct)
    {
        using var content=new StringContent(JsonSerializer.Serialize(payload),Encoding.UTF8,"application/json"); using var response=await client.PostAsync(url,content,ct);
        var body=await response.Content.ReadAsStringAsync(ct); if(!response.IsSuccessStatusCode) throw new HttpRequestException($"AI service returned {(int)response.StatusCode} {response.ReasonPhrase}: {SafeError(body)}");
        return JsonDocument.Parse(body).RootElement.Clone();
    }
    private static string SafeError(string body)=>body.Length>800?body[..800]:body;
    private static string GetMediaType(string path)=>Path.GetExtension(path).ToLowerInvariant() switch { ".png"=>"image/png",".webp"=>"image/webp",".gif"=>"image/gif",_=>"image/jpeg" };
}
