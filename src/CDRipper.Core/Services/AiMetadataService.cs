using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CDRipper.Models;

namespace CDRipper.Services;

public sealed record AiConnectionTestResult(bool Success, string Message, IReadOnlyList<string> Models);

/// <summary>Reads album details from cover photos with the user's chosen vision AI provider.</summary>
public sealed class AiMetadataService
{
    private const int MaxAttempts = 3;

    // One shared client; connections are recycled every few minutes so DNS changes are picked up.
    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    private const string Prompt = """
You are reading one or more photographs of the same audio CD (front cover, back cover or booklet). Return ONLY one JSON object, no commentary or markdown, with this exact shape:
{"artist":"","album":"","date":"","label":"","catalogNumber":"","barcode":"","otherText":"","tracks":[{"number":1,"title":"","artist":""}]}
Transcribe only evidence visible in the images. Do not invent tracks, label, dates, catalog numbers or barcodes. Use empty strings and an empty tracks array when unknown. Keep original spelling and ordering.
""";

    public async Task<AlbumMetadata> AnalyzeAsync(IReadOnlyList<string> imagePaths, AppSettings settings, CancellationToken ct)
    {
        if (imagePaths.Count == 0) throw new AiServiceException("Choose at least one cover photo.");
        var preset = AiProviders.Find(settings.AiProvider);
        RequireKey(preset, settings);
        if (string.IsNullOrWhiteSpace(settings.AiModel))
            throw new AiServiceException("Enter a vision model in Settings. Test connection lists the models available to your key.");
        var baseUri = AiProviders.ResolveBaseUrl(preset, settings.AiBaseUrl);

        var images = new List<PreparedImage>();
        foreach (var path in imagePaths.Take(4))
        {
            if (!File.Exists(path)) throw new FileNotFoundException("A selected cover photo no longer exists.", path);
            images.Add(await ImagePreparer.PrepareAsync(path, ct));
        }

        var seconds = Math.Clamp(settings.AiTimeoutSeconds, 15, 300);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            var text = preset.Kind switch
            {
                AiApiKind.Anthropic => await AnthropicAsync(preset, baseUri, images, settings, timeout.Token),
                AiApiKind.Gemini => await GeminiAsync(preset, baseUri, images, settings, timeout.Token),
                _ => await OpenAiAsync(preset, baseUri, images, settings, timeout.Token),
            };
            return AiResponseParser.Parse(text);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new AiServiceException($"The AI service did not answer within {seconds} seconds. Try again, or pick a faster model.");
        }
    }

    /// <summary>Checks the endpoint and key by listing models. Never sends a photo.</summary>
    public async Task<AiConnectionTestResult> TestConnectionAsync(AppSettings settings, CancellationToken ct)
    {
        var preset = AiProviders.Find(settings.AiProvider);
        try
        {
            RequireKey(preset, settings);
            var baseUri = AiProviders.ResolveBaseUrl(preset, settings.AiBaseUrl);
            var url = AiProviders.Combine(baseUri, preset.Kind == AiApiKind.Anthropic ? "v1/models" : "models");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var root = await SendAsync(() =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                AddAuth(preset, request, settings.ApiKey);
                return request;
            }, settings.ApiKey, timeout.Token);

            var models = ReadModelIds(root, preset.Kind);
            var message = models.Count == 0 ? "Connected." : $"Connected. {models.Count} models available.";
            if (preset.Kind != AiApiKind.AzureOpenAi && models.Count > 0 && !string.IsNullOrWhiteSpace(settings.AiModel)
                && !models.Contains(settings.AiModel.Trim(), StringComparer.OrdinalIgnoreCase))
                message += $" Note: \"{settings.AiModel}\" is not in the list. Check the model name.";
            return new AiConnectionTestResult(true, message, models);
        }
        catch (AiServiceException ex)
        {
            return new AiConnectionTestResult(false, ex.Message, []);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new AiConnectionTestResult(false, "The AI service did not respond within 20 seconds.", []);
        }
    }

    private static void RequireKey(AiProviderPreset preset, AppSettings settings)
    {
        if (preset.RequiresKey && string.IsNullOrWhiteSpace(settings.ApiKey))
            throw new AiServiceException($"Enter your {preset.Name} API key in Settings first.");
    }

    private static async Task<string> OpenAiAsync(AiProviderPreset preset, Uri baseUri, List<PreparedImage> images, AppSettings s, CancellationToken ct)
    {
        var content = new List<object> { new { type = "text", text = Prompt } };
        content.AddRange(images.Select(i => (object)new { type = "image_url", image_url = new { url = i.DataUrl } }));
        var messages = new[] { new { role = "user", content } };
        var url = AiProviders.Combine(baseUri, "chat/completions");

        JsonElement root;
        try
        {
            var payload = new { model = s.AiModel.Trim(), temperature = 0, response_format = new { type = "json_object" }, messages };
            root = await SendAsync(() => Post(url, payload, preset, s.ApiKey), s.ApiKey, ct);
        }
        catch (AiServiceException ex) when (ex.StatusCode == HttpStatusCode.BadRequest)
        {
            // Some OpenAI-compatible servers do not support JSON mode; retry once without it.
            var payload = new { model = s.AiModel.Trim(), temperature = 0, messages };
            root = await SendAsync(() => Post(url, payload, preset, s.ApiKey), s.ApiKey, ct);
        }
        return ReadString(root, "choices", 0, "message", "content");
    }

    private static async Task<string> AnthropicAsync(AiProviderPreset preset, Uri baseUri, List<PreparedImage> images, AppSettings s, CancellationToken ct)
    {
        var content = new List<object>();
        content.AddRange(images.Select(i => (object)new { type = "image", source = new { type = "base64", media_type = i.MediaType, data = i.Base64 } }));
        content.Add(new { type = "text", text = Prompt });
        var payload = new { model = s.AiModel.Trim(), max_tokens = 4096, temperature = 0, messages = new[] { new { role = "user", content } } };
        var root = await SendAsync(() => Post(AiProviders.Combine(baseUri, "v1/messages"), payload, preset, s.ApiKey), s.ApiKey, ct);

        if (root.TryGetProperty("content", out var blocks) && blocks.ValueKind == JsonValueKind.Array)
            foreach (var block in blocks.EnumerateArray())
                if (block.TryGetProperty("type", out var type) && type.GetString() == "text"
                    && block.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                    return text.GetString() ?? "";
        throw Unexpected();
    }

    private static async Task<string> GeminiAsync(AiProviderPreset preset, Uri baseUri, List<PreparedImage> images, AppSettings s, CancellationToken ct)
    {
        var model = s.AiModel.Trim();
        if (model.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) model = model["models/".Length..];
        var parts = new List<object> { new { text = Prompt } };
        parts.AddRange(images.Select(i => (object)new { inline_data = new { mime_type = i.MediaType, data = i.Base64 } }));
        var payload = new { generationConfig = new { temperature = 0, responseMimeType = "application/json" }, contents = new[] { new { role = "user", parts } } };
        var url = AiProviders.Combine(baseUri, $"models/{Uri.EscapeDataString(model)}:generateContent");
        var root = await SendAsync(() => Post(url, payload, preset, s.ApiKey), s.ApiKey, ct);

        if (root.TryGetProperty("promptFeedback", out var feedback) && feedback.TryGetProperty("blockReason", out var reason))
            throw new AiServiceException($"Gemini declined to read this photo ({reason}). Try a different photo or provider.");
        return ReadString(root, "candidates", 0, "content", "parts", 0, "text");
    }

    private static HttpRequestMessage Post(string url, object payload, AiProviderPreset preset, string apiKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
        AddAuth(preset, request, apiKey);
        return request;
    }

    private static void AddAuth(AiProviderPreset preset, HttpRequestMessage request, string apiKey)
    {
        if (preset.Kind == AiApiKind.Anthropic) request.Headers.Add("anthropic-version", "2023-06-01");
        if (string.IsNullOrWhiteSpace(apiKey)) return;
        var key = apiKey.Trim();
        switch (preset.Kind)
        {
            case AiApiKind.AzureOpenAi: request.Headers.Add("api-key", key); break;
            case AiApiKind.Anthropic: request.Headers.Add("x-api-key", key); break;
            case AiApiKind.Gemini: request.Headers.Add("x-goog-api-key", key); break;
            default: request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key); break;
        }
    }

    private static async Task<JsonElement> SendAsync(Func<HttpRequestMessage> createRequest, string apiKey, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            using var request = createRequest();
            HttpResponseMessage response;
            try
            {
                response = await Http.SendAsync(request, ct);
            }
            catch (HttpRequestException) when (attempt < MaxAttempts)
            {
                await Task.Delay(Backoff(attempt, null), ct);
                continue;
            }
            catch (HttpRequestException ex)
            {
                throw new AiServiceException($"Could not reach the AI service. Check your internet connection and the base URL.{Environment.NewLine}{Environment.NewLine}Details: {Redact(ex.Message, apiKey)}", null, ex);
            }

            using (response)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                if (response.IsSuccessStatusCode)
                {
                    try
                    {
                        using var document = JsonDocument.Parse(body);
                        return document.RootElement.Clone();
                    }
                    catch (JsonException)
                    {
                        throw new AiServiceException("The AI service returned a response that is not valid JSON.");
                    }
                }

                if (IsTransient(response.StatusCode) && attempt < MaxAttempts)
                {
                    await Task.Delay(Backoff(attempt, response.Headers.RetryAfter), ct);
                    continue;
                }
                throw AiServiceException.FromStatus(response.StatusCode, ExtractErrorMessage(body, apiKey));
            }
        }
    }

    private static bool IsTransient(HttpStatusCode code) => (int)code is 408 or 429 or 500 or 502 or 503 or 504;

    private static TimeSpan Backoff(int attempt, RetryConditionHeaderValue? retryAfter)
    {
        TimeSpan? wait = retryAfter?.Delta ?? (retryAfter?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
        wait ??= TimeSpan.FromSeconds(Math.Pow(2, attempt)) + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 500));
        return TimeSpan.FromSeconds(Math.Clamp(wait.Value.TotalSeconds, 1, 30));
    }

    internal static string ExtractErrorMessage(string body, string apiKey)
    {
        var message = body;
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0) root = root[0];
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error))
            {
                if (error.ValueKind == JsonValueKind.String) message = error.GetString() ?? body;
                else if (error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) message = m.GetString() ?? body;
            }
            else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("message", out var m2) && m2.ValueKind == JsonValueKind.String)
            {
                message = m2.GetString() ?? body;
            }
        }
        catch (JsonException)
        {
            // Not JSON (e.g. an HTML error page); use the raw text.
        }
        message = Redact(message.Trim(), apiKey);
        return message.Length > 300 ? message[..300] + "…" : message;
    }

    internal static string Redact(string text, string apiKey)
        => apiKey.Trim().Length >= 8 ? text.Replace(apiKey.Trim(), "[redacted]", StringComparison.Ordinal) : text;

    private static IReadOnlyList<string> ReadModelIds(JsonElement root, AiApiKind kind)
    {
        var ids = new List<string>();
        if (kind == AiApiKind.Gemini)
        {
            if (root.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
                foreach (var model in models.EnumerateArray())
                {
                    if (model.TryGetProperty("supportedGenerationMethods", out var methods) && methods.ValueKind == JsonValueKind.Array
                        && !methods.EnumerateArray().Any(x => x.GetString() == "generateContent")) continue;
                    if (model.TryGetProperty("name", out var name) && name.GetString() is { } n)
                        ids.Add(n.StartsWith("models/", StringComparison.Ordinal) ? n["models/".Length..] : n);
                }
        }
        else if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var model in data.EnumerateArray())
                if (model.TryGetProperty("id", out var id) && id.GetString() is { } value) ids.Add(value);
        }
        ids.Sort(StringComparer.OrdinalIgnoreCase);
        return ids;
    }

    private static string ReadString(JsonElement root, params object[] path)
    {
        var current = root;
        foreach (var step in path)
        {
            if (step is string name)
            {
                if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out var next)) throw Unexpected();
                current = next;
            }
            else if (step is int index)
            {
                if (current.ValueKind != JsonValueKind.Array || current.GetArrayLength() <= index) throw Unexpected();
                current = current[index];
            }
        }
        if (current.ValueKind != JsonValueKind.String) throw Unexpected();
        return current.GetString() ?? "";
    }

    private static AiServiceException Unexpected() => new("The AI service returned a response in an unexpected format. Check that the selected model supports images.");
}
