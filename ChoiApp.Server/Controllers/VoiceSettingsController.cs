using System.Security.Claims;
using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/voice-settings")]
[Authorize]
public class VoiceSettingsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public VoiceSettingsController(AppDbContext db, AuditService audit)
    {
        _db = db; _audit = audit;
    }

    private Guid? CurrentUserId() =>
        User.FindFirstValue(ClaimTypes.NameIdentifier) is string s && Guid.TryParse(s, out var g) ? g : null;

    [HttpGet("agents")]
    public async Task<IActionResult> GetAgentVoiceSettings(CancellationToken ct)
    {
        var uid = CurrentUserId();
        var agents = await _db.AIAgents.OrderBy(a => a.Id).ToListAsync(ct);
        var settings = await _db.AgentVoiceSettings
            .Where(v => v.UserId == null || v.UserId == uid)
            .ToListAsync(ct);

        var result = agents.Select(a =>
        {
            var userSetting = settings.FirstOrDefault(s => s.AgentRefId == a.Id && s.UserId == uid);
            var defaultSetting = settings.FirstOrDefault(s => s.AgentRefId == a.Id && s.UserId == null);
            var active = userSetting ?? defaultSetting;
            return new
            {
                agentRefId = a.Id,
                agentId = a.AgentId,
                agentName = a.Name,
                roleTitle = a.RoleTitle,
                genderPreference = active?.GenderPreference ?? "Female",
                voiceId = active?.VoiceId ?? a.VoiceId,
                language = active?.Language ?? a.VoiceLanguage,
                accentLocale = active?.AccentLocale ?? "en-US",
                speakingSpeed = active?.SpeakingSpeed ?? 1.0,
                pitch = active?.Pitch ?? 1.0,
                responseTone = active?.ResponseTone ?? "Professional",
                voiceEnabled = active?.VoiceEnabled ?? a.VoiceEnabled,
                isUserOverride = userSetting != null
            };
        });

        return Ok(result);
    }

    [HttpPut("agents/{agentRefId:int}")]
    public async Task<IActionResult> UpsertAgentVoice(int agentRefId, [FromBody] AgentVoiceSetting dto, CancellationToken ct)
    {
        var uid = CurrentUserId();
        if (uid == null) return Unauthorized();

        var existing = await _db.AgentVoiceSettings
            .FirstOrDefaultAsync(v => v.AgentRefId == agentRefId && v.UserId == uid, ct);

        if (existing == null)
        {
            existing = new AgentVoiceSetting
            {
                AgentRefId = agentRefId,
                UserId = uid
            };
            _db.AgentVoiceSettings.Add(existing);
        }

        existing.GenderPreference = dto.GenderPreference;
        existing.VoiceId = dto.VoiceId;
        existing.Language = dto.Language;
        existing.AccentLocale = dto.AccentLocale;
        existing.SpeakingSpeed = Math.Clamp(dto.SpeakingSpeed, 0.5, 2.0);
        existing.Pitch = Math.Clamp(dto.Pitch, 0.5, 2.0);
        existing.ResponseTone = dto.ResponseTone;
        existing.VoiceEnabled = dto.VoiceEnabled;
        existing.UpdatedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(uid, "AgentVoiceUpdated", "AgentVoiceSetting", existing.Id.ToString(), new { agentRefId, existing.VoiceId, existing.GenderPreference });
        return Ok(existing);
    }

    [HttpGet("providers")]
    public async Task<IActionResult> GetProviders(CancellationToken ct)
    {
        var providers = await _db.VoiceProviderConfigurations.OrderByDescending(p => p.IsDefault).ToListAsync(ct);
        return Ok(providers);
    }

    [HttpPost("providers")]
    public async Task<IActionResult> UpsertProvider([FromBody] VoiceProviderConfiguration dto, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        if (dto.IsDefault)
        {
            var others = await _db.VoiceProviderConfigurations.Where(p => p.IsDefault && p.Id != dto.Id).ToListAsync(ct);
            foreach (var o in others) o.IsDefault = false;
        }

        if (dto.Id > 0)
        {
            var existing = await _db.VoiceProviderConfigurations.FindAsync(new object[] { dto.Id }, ct);
            if (existing == null) return NotFound();
            existing.Name = dto.Name;
            existing.ProviderType = dto.ProviderType;
            existing.SttEndpoint = dto.SttEndpoint;
            existing.TtsEndpoint = dto.TtsEndpoint;
            existing.DefaultLanguage = dto.DefaultLanguage;
            existing.IsDefault = dto.IsDefault;
            existing.IsActive = dto.IsActive;
            existing.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            return Ok(existing);
        }

        dto.CreatedAt = now;
        dto.UpdatedAt = now;
        _db.VoiceProviderConfigurations.Add(dto);
        await _db.SaveChangesAsync(ct);
        return Ok(dto);
    }
}
