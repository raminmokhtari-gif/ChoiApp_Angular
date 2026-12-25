using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Services;

public class QwenOptions
{
    public string BaseUrl { get; set; } = "http://localhost:11434";
    public string Model { get; set; } = "qwen3:4b";
    public string? ApiKey { get; set; }
    public int TimeoutSeconds { get; set; } = 1800;
    public bool Enabled { get; set; } = true;
}

public class QwenMessage
{
    public string Role { get; set; } = "user";
    public string Content { get; set; } = "";
}

public class QwenRequest
{
    public string? AgentId { get; set; }
    public Guid? UserId { get; set; }
    public Guid? TaskId { get; set; }
    public List<QwenMessage> Messages { get; set; } = new();
    public bool Think { get; set; }
    public double Temperature { get; set; } = 0.3;
    public double TopP { get; set; } = 0.9;
    public int MaxTokens { get; set; } = 1024;
    public int ThinkingBudget { get; set; }
    public int ContextWindow { get; set; }
    public int TimeoutSeconds { get; set; }
    public int ReasoningReserve { get; set; }
    public string? ModelOverride { get; set; }
}

public class QwenResult
{
    public string Content { get; set; } = "";
    public string? Thinking { get; set; }
    public string Model { get; set; } = "";
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public long DurationMs { get; set; }
}

public class QwenUnavailableException : Exception
{
    public QwenUnavailableException(string message) : base(message) { }
}

public class QwenClient
{
    // Qwen3 4B on Ollama 0.40 still reasons inline when think=false. Reserve a small amount of room so a short answer is not cut off.
    private const int InlineReasoningReserve = 512;
    private readonly IHttpClientFactory _factory;
    private readonly QwenOptions _opt;
    private readonly AppDbContext _db;
    private readonly ILogger<QwenClient> _log;

    public QwenClient(IHttpClientFactory factory, QwenOptions opt, AppDbContext db, ILogger<QwenClient> log)
    {
        _factory = factory; _opt = opt; _db = db; _log = log;
    }

    public QwenOptions Options => _opt;

    public async Task<QwenResult> ChatAsync(QwenRequest req, CancellationToken ct = default)
    {
        var model = string.IsNullOrWhiteSpace(req.ModelOverride) ? _opt.Model : req.ModelOverride!;
        var baseUrl = (_opt.BaseUrl ?? "").TrimEnd('/');
        var sw = Stopwatch.StartNew();
        // Thinking tokens and answer tokens share num_predict, so the thinking budget is added on top of MaxTokens.
        var numPredict = req.MaxTokens + (req.Think ? Math.Max(0, req.ThinkingBudget) : (req.ReasoningReserve > 0 ? req.ReasoningReserve : InlineReasoningReserve));
        var options = new Dictionary<string, object>
        {
            ["temperature"] = req.Temperature,
            ["top_p"] = req.TopP,
            ["num_predict"] = numPredict
        };
        if (req.ContextWindow > 0) options["num_ctx"] = req.ContextWindow;
        // Qwen3 soft switch: when thinking is off, ask the model to skip long step-by-step reasoning.
        var messages = req.Messages.Select(m => new QwenMessage { Role = m.Role, Content = m.Content }).ToList();
        if (!req.Think)
        {
            var lastUser = messages.LastOrDefault(m => m.Role == "user");
            if (lastUser != null && !lastUser.Content.Contains("/no_think", StringComparison.OrdinalIgnoreCase))
                lastUser.Content += " /no_think";
        }
        var requestJson = JsonSerializer.Serialize(new
        {
            model,
            messages = messages.Select(m => new { role = m.Role, content = m.Content }),
            stream = false,
            think = req.Think,
            options
        });
        var timeoutSeconds = req.TimeoutSeconds > 0 ? req.TimeoutSeconds : _opt.TimeoutSeconds;

        if (!_opt.Enabled || string.IsNullOrWhiteSpace(baseUrl))
        {
            sw.Stop();
            await LogAsync(req, model, requestJson, null, "Failed", "Qwen service is not configured. Set Ai:Qwen:BaseUrl.", sw.ElapsedMilliseconds, ct);
            throw new QwenUnavailableException("The Qwen model service is not configured. Set Ai:Qwen:BaseUrl (and Ai:Qwen:Model) to a running Ollama-compatible Qwen3 4B endpoint.");
        }

        try
        {
            string body;
            var cutoff = DateTime.UtcNow.AddSeconds(-45);
            var onlineRuntime = req.UserId.HasValue && await _db.LocalRuntimeDevices
                .AnyAsync(d => d.UserId == req.UserId.Value && !d.IsRevoked && d.OllamaReachable && d.LastHeartbeatAt >= cutoff, ct);

            if (onlineRuntime)
            {
                var rtTask = new LocalRuntimeTask
                {
                    UserId = req.UserId!.Value,
                    TaskType = "qwen.chat",
                    Model = model,
                    RequestJson = requestJson,
                    Status = "Queued",
                    CreatedAt = DateTime.UtcNow
                };
                _db.LocalRuntimeTasks.Add(rtTask);
                await _db.SaveChangesAsync(ct);

                var deadline = DateTime.UtcNow.AddSeconds(Math.Min(Math.Max(15, timeoutSeconds), 300));
                while (DateTime.UtcNow < deadline)
                {
                    await Task.Delay(500, ct);
                    await _db.Entry(rtTask).ReloadAsync(ct);
                    if (rtTask.Status == "Success" && !string.IsNullOrWhiteSpace(rtTask.ResponseJson)) break;
                    if (rtTask.Status == "Failed")
                    {
                        var err = rtTask.ErrorMessage ?? "Local runtime execution failed.";
                        await LogAsync(req, model, requestJson, null, "Failed", err, sw.ElapsedMilliseconds, ct);
                        throw new QwenUnavailableException(err);
                    }
                }
                if (rtTask.Status != "Success" || string.IsNullOrWhiteSpace(rtTask.ResponseJson))
                {
                    var timeoutMsg = "Choi Local AI Runtime did not respond in time. Ensure choi-runtime.mjs and Ollama are running.";
                    await LogAsync(req, model, requestJson, null, "Failed", timeoutMsg, sw.ElapsedMilliseconds, ct);
                    throw new QwenUnavailableException(timeoutMsg);
                }
                body = rtTask.ResponseJson;
                sw.Stop();
            }
            else
            {
                var isCloud = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RAILWAY_ENVIRONMENT"))
                    || string.Equals(Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT"), "Production", StringComparison.OrdinalIgnoreCase);
                var isLocalhostUrl = baseUrl.Contains("localhost", StringComparison.OrdinalIgnoreCase)
                    || baseUrl.Contains("127.0.0.1", StringComparison.OrdinalIgnoreCase);
                if (isCloud && isLocalhostUrl)
                {
                    sw.Stop();
                    var offlineMsg = "Your Choi Local AI Agent is offline. Click 'Enable AI' to connect your PC's Ollama & Qwen3:4b runtime.";
                    await LogAsync(req, model, requestJson, null, "Failed", offlineMsg, sw.ElapsedMilliseconds, ct);
                    throw new QwenUnavailableException(offlineMsg);
                }

                var client = _factory.CreateClient("qwen");
                client.Timeout = TimeSpan.FromSeconds(Math.Max(10, timeoutSeconds));
                using var httpReq = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/api/chat");
                httpReq.Content = new StringContent(requestJson, Encoding.UTF8, "application/json");
                if (!string.IsNullOrWhiteSpace(_opt.ApiKey))
                    httpReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _opt.ApiKey);

                using var resp = await client.SendAsync(httpReq, ct);
                body = await resp.Content.ReadAsStringAsync(ct);
                sw.Stop();
                if (!resp.IsSuccessStatusCode)
                {
                    var msg = $"Qwen service returned {(int)resp.StatusCode}: {Truncate(body, 400)}";
                    await LogAsync(req, model, requestJson, body, "Failed", msg, sw.ElapsedMilliseconds, ct);
                    throw new QwenUnavailableException(msg);
                }
            }

            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var content = root.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c) ? c.GetString() ?? "" : "";
            var thinking = root.TryGetProperty("message", out var m2) && m2.TryGetProperty("thinking", out var t) ? t.GetString() : null;
            // Ollama can leave Qwen3 reasoning inline in content when think=false. Strip it so only the answer is kept.
            content = StripInlineThinking(content, ref thinking);
            var promptTokens = root.TryGetProperty("prompt_eval_count", out var pe) && pe.ValueKind == JsonValueKind.Number ? pe.GetInt32() : 0;
            var completionTokens = root.TryGetProperty("eval_count", out var ec) && ec.ValueKind == JsonValueKind.Number ? ec.GetInt32() : 0;
            var doneReason = root.TryGetProperty("done_reason", out var dr) ? dr.GetString() : null;

            if (string.IsNullOrWhiteSpace(content))
            {
                var emptyMsg = $"Qwen returned no answer text (done_reason={doneReason ?? "unknown"}, tokens={completionTokens}, num_predict={numPredict}). The token limit was reached before the answer started. Raise the agent's MaxTokens or ThinkingBudget.";
                await LogAsync(req, model, requestJson, Truncate(body, 8000), "Failed", emptyMsg, sw.ElapsedMilliseconds, ct);
                throw new QwenUnavailableException(emptyMsg);
            }

            // A cut-off generation is not a finished answer, even when it contains text.
            if (string.Equals(doneReason, "length", StringComparison.OrdinalIgnoreCase))
            {
                var cutMsg = $"Qwen hit the token limit (num_predict={numPredict}, tokens={completionTokens}) before it finished the answer. Raise the agent's MaxTokens or ThinkingBudget.";
                await LogAsync(req, model, requestJson, Truncate(body, 8000), "Failed", cutMsg, sw.ElapsedMilliseconds, ct);
                throw new QwenUnavailableException(cutMsg);
            }

            var result = new QwenResult
            {
                Content = content,
                Thinking = thinking,
                Model = model,
                PromptTokens = promptTokens,
                CompletionTokens = completionTokens,
                DurationMs = sw.ElapsedMilliseconds
            };
            await LogAsync(req, model, requestJson, Truncate(body, 8000), "Success", null, sw.ElapsedMilliseconds, ct);
            return result;
        }
        catch (QwenUnavailableException) { throw; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            sw.Stop();
            var msg = $"The Qwen model did not answer within {timeoutSeconds} seconds. It may still be busy with another task. Try again in a few minutes.";
            await LogAsync(req, model, requestJson, null, "Failed", msg, sw.ElapsedMilliseconds, CancellationToken.None);
            throw new QwenUnavailableException(msg);
        }
        catch (Exception ex)
        {
            sw.Stop();
            var msg = $"Cannot reach the Qwen service at {baseUrl}: {ex.Message}";
            await LogAsync(req, model, requestJson, null, "Failed", msg, sw.ElapsedMilliseconds, ct);
            throw new QwenUnavailableException(msg);
        }
    }

    private async Task LogAsync(QwenRequest req, string model, string requestJson, string? responseJson, string status, string? error, long durationMs, CancellationToken ct)
    {
        try
        {
            _db.ModelExecutionLogs.Add(new ModelExecutionLog
            {
                AgentId = req.AgentId,
                TaskId = req.TaskId,
                ModelName = model,
                RequestJson = Truncate(requestJson, 8000),
                ResponseJson = responseJson,
                Status = status,
                ErrorMessage = error,
                DurationMs = durationMs,
                CreatedAt = DateTime.UtcNow
            });
            if (status == "Success")
            {
                var prompt = 0; var completion = 0;
                try
                {
                    using var d = JsonDocument.Parse(responseJson ?? "{}");
                    if (d.RootElement.TryGetProperty("prompt_eval_count", out var pe) && pe.ValueKind == JsonValueKind.Number) prompt = pe.GetInt32();
                    if (d.RootElement.TryGetProperty("eval_count", out var ec) && ec.ValueKind == JsonValueKind.Number) completion = ec.GetInt32();
                }
                catch { }
                _db.ModelUsage.Add(new ModelUsage
                {
                    AgentId = req.AgentId,
                    UserId = req.UserId,
                    ModelName = model,
                    PromptTokens = prompt,
                    CompletionTokens = completion,
                    TotalTokens = prompt + completion,
                    LatencyMs = durationMs,
                    CreatedAt = DateTime.UtcNow
                });
            }
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not write model execution log");
        }
    }

    private static string StripInlineThinking(string content, ref string? thinking)
    {
        var end = content.LastIndexOf("</think>", StringComparison.OrdinalIgnoreCase);
        if (end >= 0)
        {
            var inline = content[..end];
            var start = inline.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
            if (start >= 0) inline = inline[(start + 7)..];
            if (string.IsNullOrWhiteSpace(thinking)) thinking = inline.Trim();
            content = content[(end + 8)..];
        }
        else
        {
            var open = content.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
            if (open >= 0)
            {
                if (string.IsNullOrWhiteSpace(thinking)) thinking = content[(open + 7)..].Trim();
                content = content[..open];
            }
        }
        return content.Trim();
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
