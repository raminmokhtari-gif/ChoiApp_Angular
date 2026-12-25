using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/runtime")]
public class RuntimeController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public RuntimeController(AppDbContext db, AuditService audit)
    {
        _db = db; _audit = audit;
    }

    private Guid? CurrentUserId() =>
        User.FindFirstValue(ClaimTypes.NameIdentifier) is string s && Guid.TryParse(s, out var g) ? g : null;

    private static string HashToken(string raw)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexString(bytes);
    }

    private async Task<LocalRuntimeDevice?> AuthenticateRuntimeAsync(CancellationToken ct)
    {
        if (!Request.Headers.TryGetValue("X-Choi-Runtime-Token", out var vals)) return null;
        var raw = vals.FirstOrDefault()?.Trim();
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var hash = HashToken(raw);
        return await _db.LocalRuntimeDevices.FirstOrDefaultAsync(d => d.TokenHash == hash && !d.IsRevoked, ct);
    }

    public record PairRequest(string? DeviceName);

    [HttpPost("pair")]
    [Authorize]
    public async Task<IActionResult> PairDevice([FromBody] PairRequest? req, CancellationToken ct)
    {
        var uid = CurrentUserId();
        if (uid == null) return Unauthorized();

        var rawToken = "choi_rt_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .Replace("+", "-").Replace("/", "_").TrimEnd('=');
        var device = new LocalRuntimeDevice
        {
            UserId = uid.Value,
            DeviceName = string.IsNullOrWhiteSpace(req?.DeviceName) ? "My PC" : req!.DeviceName!.Trim(),
            TokenHash = HashToken(rawToken),
            DefaultModel = "qwen3:4b",
            CreatedAt = DateTime.UtcNow
        };
        _db.LocalRuntimeDevices.Add(device);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(uid, "RuntimeDevicePaired", "LocalRuntimeDevice", device.Id.ToString(), new { device.DeviceName });

        return Ok(new
        {
            deviceId = device.Id,
            deviceName = device.DeviceName,
            runtimeToken = rawToken
        });
    }

    [HttpGet("devices")]
    [Authorize]
    public async Task<IActionResult> ListDevices(CancellationToken ct)
    {
        var uid = CurrentUserId();
        if (uid == null) return Unauthorized();
        var cutoff = DateTime.UtcNow.AddSeconds(-45);
        var devices = await _db.LocalRuntimeDevices
            .Where(d => d.UserId == uid && !d.IsRevoked)
            .OrderByDescending(d => d.LastHeartbeatAt ?? d.CreatedAt)
            .ToListAsync(ct);

        return Ok(devices.Select(d => new
        {
            d.Id,
            d.DeviceName,
            d.OsInfo,
            d.DefaultModel,
            d.OllamaReachable,
            d.InstalledModelsJson,
            d.LastHeartbeatAt,
            online = d.LastHeartbeatAt.HasValue && d.LastHeartbeatAt.Value >= cutoff
        }));
    }

    [HttpDelete("devices/{id:guid}")]
    [Authorize]
    public async Task<IActionResult> RevokeDevice(Guid id, CancellationToken ct)
    {
        var uid = CurrentUserId();
        if (uid == null) return Unauthorized();
        var device = await _db.LocalRuntimeDevices.FirstOrDefaultAsync(d => d.Id == id && d.UserId == uid, ct);
        if (device == null) return NotFound();
        device.IsRevoked = true;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(uid, "RuntimeDeviceRevoked", "LocalRuntimeDevice", id.ToString());
        return Ok(new { revoked = true });
    }

    public record HeartbeatRequest(string? OsInfo, bool OllamaReachable, string? InstalledModelsJson, string? DefaultModel);

    [HttpPost("heartbeat")]
    [AllowAnonymous]
    public async Task<IActionResult> Heartbeat([FromBody] HeartbeatRequest req, CancellationToken ct)
    {
        var device = await AuthenticateRuntimeAsync(ct);
        if (device == null) return Unauthorized(new { error = "Invalid or revoked runtime token." });

        device.LastHeartbeatAt = DateTime.UtcNow;
        device.OllamaReachable = req.OllamaReachable;
        if (!string.IsNullOrWhiteSpace(req.OsInfo)) device.OsInfo = req.OsInfo;
        if (!string.IsNullOrWhiteSpace(req.InstalledModelsJson)) device.InstalledModelsJson = req.InstalledModelsJson;
        if (!string.IsNullOrWhiteSpace(req.DefaultModel)) device.DefaultModel = req.DefaultModel;
        await _db.SaveChangesAsync(ct);

        return Ok(new { ok = true, deviceId = device.Id, serverTimeUtc = DateTime.UtcNow });
    }

    [HttpGet("tasks/next")]
    [AllowAnonymous]
    public async Task<IActionResult> NextTask(CancellationToken ct)
    {
        var device = await AuthenticateRuntimeAsync(ct);
        if (device == null) return Unauthorized(new { error = "Invalid or revoked runtime token." });

        device.LastHeartbeatAt = DateTime.UtcNow;
        var task = await _db.LocalRuntimeTasks
            .Where(t => t.UserId == device.UserId && t.Status == "Queued")
            .OrderBy(t => t.CreatedAt)
            .FirstOrDefaultAsync(ct);

        if (task == null)
        {
            await _db.SaveChangesAsync(ct);
            return NoContent();
        }

        task.Status = "Running";
        task.DeviceId = device.Id;
        task.ClaimedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Ok(new
        {
            taskId = task.Id,
            task.TaskType,
            task.Model,
            task.RequestJson
        });
    }

    public record CompleteTaskRequest(string Status, string? ResponseJson, string? ErrorMessage, long DurationMs);

    [HttpPost("tasks/{id:guid}/complete")]
    [AllowAnonymous]
    public async Task<IActionResult> CompleteTask(Guid id, [FromBody] CompleteTaskRequest req, CancellationToken ct)
    {
        var device = await AuthenticateRuntimeAsync(ct);
        if (device == null) return Unauthorized(new { error = "Invalid or revoked runtime token." });

        var task = await _db.LocalRuntimeTasks.FirstOrDefaultAsync(t => t.Id == id && t.UserId == device.UserId, ct);
        if (task == null) return NotFound();

        task.Status = req.Status == "Success" ? "Success" : "Failed";
        task.ResponseJson = req.ResponseJson;
        task.ErrorMessage = req.ErrorMessage;
        task.DurationMs = req.DurationMs;
        task.CompletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);

        return Ok(new { ok = true });
    }

    [HttpPost("test-automation")]
    [Authorize]
    public async Task<IActionResult> TestAutomation([FromServices] ToolRegistryService tools, CancellationToken ct)
    {
        var uid = CurrentUserId();
        if (uid == null) return Unauthorized();

        var summary = await tools.ExecuteAuthorizedContextToolsAsync(uid.Value, "customer report status", ct);
        await _audit.WriteAsync(uid, "runtime.test_automation", "ToolRegistry", "all", new { hasResult = !string.IsNullOrWhiteSpace(summary) });
        return Ok(new
        {
            ok = true,
            toolsAvailable = tools.GetAvailableTools().Count,
            result = string.IsNullOrWhiteSpace(summary) ? "Authorized tools verified (no matching data)." : summary.Trim()
        });
    }
}
