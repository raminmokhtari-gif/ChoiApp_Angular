using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ChoiApp.Server.Services;

public class VoiceOptions
{
    public SttOptions Stt { get; set; } = new();
    public TtsOptions Tts { get; set; } = new();
}

public class SttOptions
{
    public string BaseUrl { get; set; } = "";
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "whisper-1";
    public string Language { get; set; } = "en";
}

public class TtsOptions
{
    public string BaseUrl { get; set; } = "";
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "tts-1";
    public string Voice { get; set; } = "alloy";
}

public class VoiceNotConfiguredException : Exception
{
    public VoiceNotConfiguredException(string message) : base(message) { }
}

public class VoiceService
{
    private readonly IHttpClientFactory _factory;
    private readonly VoiceOptions _opt;

    public VoiceService(IHttpClientFactory factory, VoiceOptions opt)
    {
        _factory = factory; _opt = opt;
    }

    public VoiceOptions Options => _opt;

    public bool SttConfigured => !string.IsNullOrWhiteSpace(_opt.Stt.BaseUrl);
    public bool TtsConfigured => !string.IsNullOrWhiteSpace(_opt.Tts.BaseUrl);

    public async Task<string> TranscribeAsync(Stream audio, string fileName, string contentType, CancellationToken ct = default)
    {
        if (!SttConfigured)
            throw new VoiceNotConfiguredException("Speech-to-text is not configured. Set Voice:Stt:BaseUrl and Voice:Stt:ApiKey to an OpenAI-compatible transcription service (for example Whisper).");

        var client = _factory.CreateClient("voice");
        client.Timeout = TimeSpan.FromSeconds(120);
        using var form = new MultipartFormDataContent();
        var fileContent = new StreamContent(audio);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue(string.IsNullOrWhiteSpace(contentType) ? "audio/webm" : contentType);
        form.Add(fileContent, "file", string.IsNullOrWhiteSpace(fileName) ? "speech.webm" : fileName);
        form.Add(new StringContent(_opt.Stt.Model), "model");
        if (!string.IsNullOrWhiteSpace(_opt.Stt.Language)) form.Add(new StringContent(_opt.Stt.Language), "language");

        using var req = new HttpRequestMessage(HttpMethod.Post, $"{_opt.Stt.BaseUrl.TrimEnd('/')}/audio/transcriptions") { Content = form };
        if (!string.IsNullOrWhiteSpace(_opt.Stt.ApiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _opt.Stt.ApiKey);

        using var resp = await client.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
            throw new VoiceNotConfiguredException($"Speech-to-text service returned {(int)resp.StatusCode}: {body[..Math.Min(body.Length, 300)]}");

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.TryGetProperty("text", out var t) ? (t.GetString() ?? "").Trim() : "";
    }

    public async Task<(byte[] Audio, string ContentType)> SynthesizeAsync(string text, string? voice, CancellationToken ct = default)
    {
        if (!TtsConfigured)
            throw new VoiceNotConfiguredException("Text-to-speech is not configured. Set Voice:Tts:BaseUrl and Voice:Tts:ApiKey to an OpenAI-compatible speech service.");

        var client = _factory.CreateClient("voice");
        client.Timeout = TimeSpan.FromSeconds(120);
        var payload = JsonSerializer.Serialize(new
        {
            model = _opt.Tts.Model,
            input = text,
            voice = string.IsNullOrWhiteSpace(voice) ? _opt.Tts.Voice : voice,
            response_format = "mp3"
        });
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{_opt.Tts.BaseUrl.TrimEnd('/')}/audio/speech")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(_opt.Tts.ApiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _opt.Tts.ApiKey);

        using var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            var body = await resp.Content.ReadAsStringAsync(ct);
            throw new VoiceNotConfiguredException($"Text-to-speech service returned {(int)resp.StatusCode}: {body[..Math.Min(body.Length, 300)]}");
        }
        var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
        var ctHeader = resp.Content.Headers.ContentType?.ToString() ?? "audio/mpeg";
        return (bytes, ctHeader);
    }
}
