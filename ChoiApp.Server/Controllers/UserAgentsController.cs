using System.Security.Claims;
using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/user-agents")]
[Authorize]
public class UserAgentsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public UserAgentsController(AppDbContext db, AuditService audit)
    {
        _db = db; _audit = audit;
    }

    private Guid? CurrentUserId() =>
        User.FindFirstValue(ClaimTypes.NameIdentifier) is string s && Guid.TryParse(s, out var g) ? g : null;

    [HttpGet]
    public async Task<IActionResult> ListMyAgents(CancellationToken ct)
    {
        var uid = CurrentUserId();
        if (uid == null) return Unauthorized();

        var agents = await _db.AIAgents.OrderBy(a => a.Id).ToListAsync(ct);
        var profiles = await _db.UserAgentProfiles.Where(p => p.UserId == uid).ToListAsync(ct);

        var result = agents.Select(a =>
        {
            var p = profiles.FirstOrDefault(x => x.AgentRefId == a.Id);
            return new
            {
                agentRefId = a.Id,
                agentId = a.AgentId,
                name = p?.CustomName ?? a.Name,
                roleTitle = a.RoleTitle,
                responsibilities = p?.CustomResponsibilities ?? a.Responsibilities,
                instructions = p?.CustomInstructions ?? a.SystemInstructions,
                businessKnowledge = p?.BusinessKnowledge ?? "",
                preferredModel = p?.PreferredModel,
                isActive = p?.IsActive ?? a.IsActive,
                hasUserOverride = p != null
            };
        });

        return Ok(result);
    }

    [HttpPut("{agentRefId:int}")]
    public async Task<IActionResult> UpsertProfile(int agentRefId, [FromBody] UserAgentProfile dto, CancellationToken ct)
    {
        var uid = CurrentUserId();
        if (uid == null) return Unauthorized();

        var existing = await _db.UserAgentProfiles.FirstOrDefaultAsync(p => p.UserId == uid && p.AgentRefId == agentRefId, ct);
        var now = DateTime.UtcNow;
        if (existing == null)
        {
            existing = new UserAgentProfile
            {
                UserId = uid.Value,
                AgentRefId = agentRefId,
                CreatedAt = now
            };
            _db.UserAgentProfiles.Add(existing);
        }

        existing.CustomName = dto.CustomName;
        existing.CustomResponsibilities = dto.CustomResponsibilities;
        existing.CustomInstructions = dto.CustomInstructions;
        existing.BusinessKnowledge = dto.BusinessKnowledge;
        existing.PreferredModel = dto.PreferredModel;
        existing.IsActive = dto.IsActive;
        existing.UpdatedAt = now;

        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(uid, "UserAgentProfileUpdated", "UserAgentProfile", existing.Id.ToString(), new { agentRefId });
        return Ok(existing);
    }

    [HttpGet("{agentRefId:int}/memory")]
    public async Task<IActionResult> GetMemory(int agentRefId, CancellationToken ct)
    {
        var uid = CurrentUserId();
        if (uid == null) return Unauthorized();
        var memories = await _db.AgentMemories
            .Where(m => m.UserId == uid && m.AgentRefId == agentRefId)
            .OrderByDescending(m => m.UpdatedAt)
            .ToListAsync(ct);
        return Ok(memories);
    }

    [HttpPost("{agentRefId:int}/memory")]
    public async Task<IActionResult> UpsertMemory(int agentRefId, [FromBody] AgentMemory dto, CancellationToken ct)
    {
        var uid = CurrentUserId();
        if (uid == null) return Unauthorized();

        var existing = await _db.AgentMemories
            .FirstOrDefaultAsync(m => m.UserId == uid && m.AgentRefId == agentRefId && m.MemoryKey == dto.MemoryKey, ct);
        var now = DateTime.UtcNow;
        if (existing == null)
        {
            existing = new AgentMemory
            {
                UserId = uid.Value,
                AgentRefId = agentRefId,
                MemoryKey = dto.MemoryKey,
                CreatedAt = now
            };
            _db.AgentMemories.Add(existing);
        }

        existing.MemoryValue = dto.MemoryValue;
        existing.Category = string.IsNullOrWhiteSpace(dto.Category) ? "General" : dto.Category;
        existing.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);
        return Ok(existing);
    }
}
