using ChoiApp.Server.Data;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/agents")]
[Authorize]
public class AgentsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;
    private readonly QwenClient _qwen;

    public AgentsController(AppDbContext db, AuditService audit, QwenClient qwen)
    {
        _db = db; _audit = audit; _qwen = qwen;
    }

    [HttpGet]
    public async Task<IActionResult> List()
    {
        if (!User.HasPermission("agents.view")) return Forbid();
        var agents = await _db.AIAgents.OrderBy(a => a.AgentId).Select(a => new
        {
            a.Id, a.AgentId, a.Name, a.RoleTitle, a.IsActive, a.ThinkingEnabled, a.VoiceEnabled, a.VoiceId, a.VoiceLanguage, a.UpdatedAt
        }).ToListAsync();
        var perf = await _db.AgentPerformance.ToListAsync();
        var openTasks = await _db.Tasks.Where(t => t.AgentId != null && (t.Status == "Pending" || t.Status == "InProgress"))
            .GroupBy(t => t.AgentId!).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var result = agents.Select(a => new
        {
            a.Id, a.AgentId, a.Name, a.RoleTitle, a.IsActive, a.ThinkingEnabled, a.VoiceEnabled, a.VoiceId, a.VoiceLanguage,
            ThinkingModeAvailable = _qwen.Options.Enabled,
            ActiveTasks = openTasks.FirstOrDefault(t => t.Key == a.AgentId)?.Count ?? 0,
            TasksCompleted = perf.Where(p => p.AgentId == a.AgentId).Sum(p => p.TasksCompleted),
            TasksFailed = perf.Where(p => p.AgentId == a.AgentId).Sum(p => p.TasksFailed)
        });
        return Ok(result);
    }

    [HttpGet("{agentId}")]
    public async Task<IActionResult> Get(string agentId)
    {
        if (!User.HasPermission("agents.view")) return Forbid();
        var a = await _db.AIAgents
            .Include(x => x.Configurations).Include(x => x.Instructions).Include(x => x.Skills)
            .Include(x => x.AgentTools).Include(x => x.ModelConfigurations)
            .FirstOrDefaultAsync(x => x.AgentId == agentId);
        if (a == null) return NotFound(new { error = "Agent was not found." });
        var workflows = await _db.WorkflowAgentMappings.Where(m => m.AgentId == agentId)
            .Select(m => new { m.Workflow!.WorkflowCode, m.Workflow.Name, Step = m.Step!.Name, m.Step.Kind }).ToListAsync();
        var tasks = await _db.Tasks.Where(t => t.AgentId == agentId).OrderByDescending(t => t.CreatedAt).Take(20)
            .Select(t => new { t.Id, t.Title, t.Kind, t.Status, t.CreatedAt, t.CompletedAt }).ToListAsync();
        var perf = await _db.AgentPerformance.Where(p => p.AgentId == agentId).OrderByDescending(p => p.PeriodStart).Take(6).ToListAsync();
        var model = a.ModelConfigurations.FirstOrDefault(m => m.IsActive);
        return Ok(new
        {
            a.Id, a.AgentId, a.Name, a.RoleTitle, a.JobDescription, a.SystemInstructions, a.Responsibilities,
            a.KnowledgeBaseAccess, a.Tools, a.Permissions, a.IsActive, a.ThinkingEnabled, a.VoiceEnabled, a.VoiceId, a.VoiceLanguage,
            configuration = a.Configurations.Select(c => new { c.Temperature, c.TopP, c.MaxTokens, c.ContextWindow, c.ThinkingEnabled, c.ThinkingBudget, c.ResponseStyle }).FirstOrDefault(),
            instructions = a.Instructions.OrderBy(i => i.Priority).Select(i => new { i.Id, i.Title, i.Content, i.Priority, i.IsActive }),
            skills = a.Skills.Select(s => new { s.Id, s.Name, s.Description, s.Level }),
            agentTools = a.AgentTools.Select(t => new { t.Id, t.ToolName, t.Description, t.PermissionLevel, t.IsEnabled }),
            modelConfiguration = model == null ? null : new { model.Provider, model.ModelName, model.BaseUrl, model.Temperature, model.TopP, model.MaxTokens, model.ThinkingEnabled, model.ThinkingBudget },
            workflows,
            tasks,
            performance = perf
        });
    }

    public record UpdateAgentRequest(string? Name, string? RoleTitle, string? SystemInstructions, bool? IsActive, bool? ThinkingEnabled, bool? VoiceEnabled, string? VoiceId, double? Temperature, int? MaxTokens);

    [HttpPut("{agentId}")]
    public async Task<IActionResult> Update(string agentId, [FromBody] UpdateAgentRequest req)
    {
        if (!User.HasPermission("agents.manage")) return Forbid();
        var a = await _db.AIAgents.Include(x => x.Configurations).Include(x => x.ModelConfigurations).FirstOrDefaultAsync(x => x.AgentId == agentId);
        if (a == null) return NotFound(new { error = "Agent was not found." });
        if (req.Name != null) a.Name = req.Name.Trim();
        if (req.RoleTitle != null) a.RoleTitle = req.RoleTitle.Trim();
        if (req.SystemInstructions != null) a.SystemInstructions = req.SystemInstructions;
        if (req.IsActive.HasValue) a.IsActive = req.IsActive.Value;
        if (req.ThinkingEnabled.HasValue)
        {
            a.ThinkingEnabled = req.ThinkingEnabled.Value;
            foreach (var c in a.Configurations) c.ThinkingEnabled = req.ThinkingEnabled.Value;
            foreach (var m in a.ModelConfigurations) m.ThinkingEnabled = req.ThinkingEnabled.Value;
        }
        if (req.VoiceEnabled.HasValue) a.VoiceEnabled = req.VoiceEnabled.Value;
        if (!string.IsNullOrWhiteSpace(req.VoiceId)) a.VoiceId = req.VoiceId!;
        if (req.Temperature.HasValue)
        {
            if (req.Temperature < 0 || req.Temperature > 2) return BadRequest(new { error = "Temperature must be between 0 and 2." });
            foreach (var c in a.Configurations) c.Temperature = req.Temperature.Value;
        }
        if (req.MaxTokens.HasValue)
        {
            if (req.MaxTokens < 128 || req.MaxTokens > 8192) return BadRequest(new { error = "Max tokens must be between 128 and 8192." });
            foreach (var c in a.Configurations) c.MaxTokens = req.MaxTokens.Value;
        }
        a.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _audit.WriteAsync(User.UserId(), "agent.update", "AIAgent", agentId, new { req.Name, req.IsActive, req.ThinkingEnabled, req.VoiceEnabled });
        return Ok(new { ok = true });
    }
}
