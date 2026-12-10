using System.Net;

namespace CDRipper.Services;

public enum AiApiKind { OpenAiCompatible, AzureOpenAi, Anthropic, Gemini }

public sealed record AiProviderPreset(
    string Name,
    AiApiKind Kind,
    string DefaultBaseUrl,
    string SuggestedModel,
    bool RequiresKey,
    string KeyPageUrl,
    string Hint);

public static class AiProviders
{
    public static IReadOnlyList<AiProviderPreset> All { get; } =
    [
        new("OpenAI", AiApiKind.OpenAiCompatible, WebAddress.Https("api.openai.com/v1"), "gpt-4.1-mini", true,
            WebAddress.Https("platform.openai.com/api-keys"), "Paste an OpenAI API key. Leave the base URL blank."),
        new("Anthropic", AiApiKind.Anthropic, WebAddress.Https("api.anthropic.com"), "claude-sonnet-4-5", true,
            WebAddress.Https("console.anthropic.com/settings/keys"), "Paste an Anthropic (Claude) API key. Leave the base URL blank."),
        new("Google Gemini", AiApiKind.Gemini, WebAddress.Https("generativelanguage.googleapis.com/v1beta"), "gemini-2.5-flash", true,
            WebAddress.Https("aistudio.google.com/apikey"), "Paste a Google AI Studio API key. Leave the base URL blank."),
        new("Azure OpenAI", AiApiKind.AzureOpenAi, "", "", true,
            WebAddress.Https("ai.azure.com"), "Enter your resource endpoint (https://YOUR-RESOURCE.openai.azure.com), the key, and your deployment name as the model."),
        new("Mistral", AiApiKind.OpenAiCompatible, WebAddress.Https("api.mistral.ai/v1"), "", true,
            WebAddress.Https("console.mistral.ai/api-keys"), "Paste a Mistral API key, then use Test connection to pick a vision model."),
        new("xAI (Grok)", AiApiKind.OpenAiCompatible, WebAddress.Https("api.x.ai/v1"), "", true,
            WebAddress.Https("console.x.ai"), "Paste an xAI API key, then use Test connection to pick a vision model."),
        new("Groq", AiApiKind.OpenAiCompatible, WebAddress.Https("api.groq.com/openai/v1"), "", true,
            WebAddress.Https("console.groq.com/keys"), "Paste a Groq API key, then use Test connection to pick a vision model."),
        new("OpenRouter", AiApiKind.OpenAiCompatible, WebAddress.Https("openrouter.ai/api/v1"), "", true,
            WebAddress.Https("openrouter.ai/keys"), "One OpenRouter key gives access to many providers. Use Test connection to pick a vision model."),
        new("Ollama (local)", AiApiKind.OpenAiCompatible, WebAddress.Http("localhost:11434/v1"), "", false,
            WebAddress.Https("ollama.com/download"), "Free and private: runs on this PC. Install Ollama, pull a vision model, then use Test connection. No key needed."),
        new("LM Studio (local)", AiApiKind.OpenAiCompatible, WebAddress.Http("localhost:1234/v1"), "", false,
            WebAddress.Https("lmstudio.ai"), "Free and private: start LM Studio's local server with a vision model loaded. No key needed."),
        new("Custom (OpenAI-compatible)", AiApiKind.OpenAiCompatible, "", "", false,
            "", "Any server that speaks the OpenAI chat completions API. Enter its base URL (ending in /v1)."),
    ];

    /// <summary>Finds a preset by name; also maps names saved by older versions ("OpenAI compatible", "Gemini").</summary>
    public static AiProviderPreset Find(string? name)
    {
        var value = (name ?? "").Trim();
        var exact = All.FirstOrDefault(p => p.Name.Equals(value, StringComparison.OrdinalIgnoreCase));
        if (exact is not null) return exact;
        var lower = value.ToLowerInvariant();
        if (lower.Contains("anthropic") || lower.Contains("claude")) return Get("Anthropic");
        if (lower.Contains("gemini") || lower.Contains("google")) return Get("Google Gemini");
        if (lower.Contains("azure")) return Get("Azure OpenAI");
        if (lower.Contains("ollama")) return Get("Ollama (local)");
        if (lower.Contains("lm studio")) return Get("LM Studio (local)");
        return All[0];
    }

    public static Uri ResolveBaseUrl(AiProviderPreset preset, string? configured)
    {
        var value = (configured ?? "").Trim().TrimEnd('/');
        var belongsToOtherProvider = All.Any(p => !ReferenceEquals(p, preset) && p.DefaultBaseUrl.Length > 0
            && string.Equals(p.DefaultBaseUrl, value, StringComparison.OrdinalIgnoreCase));
        if (value.Length == 0 || belongsToOtherProvider) value = preset.DefaultBaseUrl;

        if (value.Length == 0)
            throw new AiServiceException(preset.Kind == AiApiKind.AzureOpenAi
                ? "Enter your Azure OpenAI endpoint in Settings, for example https://YOUR-RESOURCE.openai.azure.com"
                : "Enter the AI server's base URL in Settings.");

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw new AiServiceException($"\"{value}\" is not a valid web address.");
        if (uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback)
            throw new AiServiceException("For safety the AI address must use HTTPS. Plain HTTP is only allowed for servers on this PC (localhost), such as Ollama.");

        if (preset.Kind == AiApiKind.AzureOpenAi && !uri.AbsolutePath.Contains("/openai", StringComparison.OrdinalIgnoreCase))
            uri = new Uri(uri.GetLeftPart(UriPartial.Authority) + "/openai/v1");
        return uri;
    }

    public static string Combine(Uri baseUri, string relative) => baseUri.ToString().TrimEnd('/') + "/" + relative.TrimStart('/');

    private static AiProviderPreset Get(string name) => All.First(p => p.Name == name);
}

public sealed class AiServiceException : Exception
{
    public HttpStatusCode? StatusCode { get; }

    public AiServiceException(string message, HttpStatusCode? statusCode = null, Exception? inner = null)
        : base(message, inner) => StatusCode = statusCode;

    public static AiServiceException FromStatus(HttpStatusCode code, string detail)
    {
        var friendly = (int)code switch
        {
            400 => "The AI service rejected the request. Check that the selected model can read images.",
            401 => "The API key was rejected. Check that it was copied correctly and has not been revoked.",
            403 => "This API key is not allowed to use that model or endpoint.",
            404 => "The model or address was not found. Check the model name and base URL.",
            413 => "The photo is too large for this AI service.",
            429 => "The AI service is rate-limiting this key or the account is out of credit. Wait a moment or check billing.",
            >= 500 => "The AI service is having problems right now. Try again in a few minutes.",
            _ => $"The AI service returned an error ({(int)code}).",
        };
        return new AiServiceException(string.IsNullOrWhiteSpace(detail) ? friendly : $"{friendly}{Environment.NewLine}{Environment.NewLine}Details: {detail}", code);
    }
}
