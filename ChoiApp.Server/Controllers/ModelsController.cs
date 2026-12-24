using System.Security.Claims;
using System.Text;
using System.Text.Json;
using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/models")]
[Authorize]
public class ModelsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly IHttpClientFactory _http;
    private readonly QwenClient _qwen;
    private readonly AuditService _audit;

    public ModelsController(AppDbContext db, IHttpClientFactory http, QwenClient qwen, AuditService audit)
    {
        _db = db; _http = http; _qwen = qwen; _audit = audit;
    }

    private Guid? CurrentUserId() =>
        User.FindFirstValue(ClaimTypes.NameIdentifier) is string s && Guid.TryParse(s, out var g) ? g : null;

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var items = await _db.ModelConfigurations.OrderByDescending(x => x.IsDefault).ThenBy(x => x.Name).ToListAsync(ct);
        return Ok(items);
    }

    [HttpPost]
    public async Task<IActionResult> Upsert([FromBody] ModelConfiguration dto, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        if (dto.IsDefault)
        {
            var others = await _db.ModelConfigurations.Where(x => x.IsDefault && x.Id != dto.Id).ToListAsync(ct);
            foreach (var o in others) o.IsDefault = false;
        }

        if (dto.Id > 0)
        {
            var existing = await _db.ModelConfigurations.FindAsync(new object[] { dto.Id }, ct);
            if (existing == null) return NotFound();
            existing.Name = dto.Name;
            existing.Provider = dto.Provider;
            existing.EndpointUrl = dto.EndpointUrl;
            existing.ModelIdentifier = dto.ModelIdentifier;
            existing.ModelVersion = dto.ModelVersion;
            existing.ContextLength = dto.ContextLength;
            existing.Temperature = dto.Temperature;
            existing.TopP = dto.TopP;
            existing.MaxTokens = dto.MaxTokens;
            existing.IsDefault = dto.IsDefault;
            existing.IsActive = dto.IsActive;
            existing.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            await _audit.WriteAsync(CurrentUserId(), "ModelConfigUpdated", "ModelConfiguration", existing.Id.ToString(), new { existing.ModelIdentifier });
            return Ok(existing);
        }

        dto.CreatedAt = now;
        dto.UpdatedAt = now;
        _db.ModelConfigurations.Add(dto);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(CurrentUserId(), "ModelConfigCreated", "ModelConfiguration", dto.Id.ToString(), new { dto.ModelIdentifier });
        return Ok(dto);
    }

    [HttpGet("ollama/status")]
    public async Task<IActionResult> OllamaStatus([FromQuery] string? endpoint, CancellationToken ct)
    {
        var baseUrl = string.IsNullOrWhiteSpace(endpoint)
            ? (_qwen.Options.BaseUrl ?? "http://localhost:11434").TrimEnd('/')
            : endpoint.TrimEnd('/');

        try
        {
            var client = _http.CreateClient("qwen");
            client.Timeout = TimeSpan.FromSeconds(5);
            var versionRes = await client.GetAsync($"{baseUrl}/api/version", ct);
            var tagsRes = await client.GetAsync($"{baseUrl}/api/tags", ct);

            string? version = null;
            if (versionRes.IsSuccessStatusCode)
            {
                using var vdoc = JsonDocument.Parse(await versionRes.Content.ReadAsStringAsync(ct));
                if (vdoc.RootElement.TryGetProperty("version", out var vp)) version = vp.GetString();
            }

            var models = new List<object>();
            if (tagsRes.IsSuccessStatusCode)
            {
                using var tdoc = JsonDocument.Parse(await tagsRes.Content.ReadAsStringAsync(ct));
                if (tdoc.RootElement.TryGetProperty("models", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var m in arr.EnumerateArray())
                    {
                        models.Add(new
                        {
                            name = m.TryGetProperty("name", out var n) ? n.GetString() : "",
                            size = m.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0,
                            modifiedAt = m.TryGetProperty("modified_at", out var ma) ? ma.GetString() : null
                        });
                    }
                }
            }

            return Ok(new { reachable = versionRes.IsSuccessStatusCode || tagsRes.IsSuccessStatusCode, endpoint = baseUrl, version, models });
        }
        catch (Exception ex)
        {
            return Ok(new { reachable = false, endpoint = baseUrl, error = ex.Message, models = Array.Empty<object>() });
        }
    }

    public record PullModelRequest(string Model, string? Endpoint);

    [HttpPost("ollama/pull")]
    public async Task<IActionResult> PullModel([FromBody] PullModelRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Model)) return BadRequest(new { error = "Model identifier is required." });
        var baseUrl = string.IsNullOrWhiteSpace(req.Endpoint)
            ? (_qwen.Options.BaseUrl ?? "http://localhost:11434").TrimEnd('/')
            : req.Endpoint.TrimEnd('/');

        var client = _http.CreateClient("qwen");
        client.Timeout = TimeSpan.FromMinutes(10);
        var payload = JsonSerializer.Serialize(new { name = req.Model.Trim(), stream = false });
        var res = await client.PostAsync($"{baseUrl}/api/pull", new StringContent(payload, Encoding.UTF8, "application/json"), ct);
        var body = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode) return StatusCode((int)res.StatusCode, new { error = body });

        await _audit.WriteAsync(CurrentUserId(), "OllamaModelPulled", "ModelConfiguration", req.Model, new { baseUrl });
        return Ok(new { status = "pulled", model = req.Model, endpoint = baseUrl });
    }

    public record TestModelRequest(string? Model, string? Prompt);

    [HttpPost("test")]
    public async Task<IActionResult> TestModel([FromBody] TestModelRequest req, CancellationToken ct)
    {
        var result = await _qwen.ChatAsync(new QwenRequest
        {
            UserId = CurrentUserId(),
            ModelOverride = string.IsNullOrWhiteSpace(req.Model) ? null : req.Model.Trim(),
            Messages = new List<QwenMessage>
            {
                new() { Role = "user", Content = string.IsNullOrWhiteSpace(req.Prompt) ? "Reply with OK if you are operational." : req.Prompt }
            },
            MaxTokens = 128,
            Temperature = 0.2
        }, ct);

        return Ok(new { ok = true, result.Model, result.Content, result.DurationMs });
    }
}
