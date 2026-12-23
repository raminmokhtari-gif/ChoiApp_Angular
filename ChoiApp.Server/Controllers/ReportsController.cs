using ChoiApp.Server.Data;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize]
public class ReportsController : ControllerBase
{
    private readonly AppDbContext _db;
    public ReportsController(AppDbContext db) { _db = db; }

    [HttpGet("summary")]
    public async Task<IActionResult> Summary()
    {
        if (!User.HasPermission("reports.view")) return Forbid();
        var executions = await _db.WorkflowExecutions.AsNoTracking().Include(e => e.Workflow).ToListAsync();
        var wfs = await _db.Workflows.AsNoTracking().Include(w => w.Steps).OrderBy(w => w.WorkflowCode).ToListAsync();
        var agents = await _db.AIAgents.AsNoTracking().OrderBy(a => a.AgentId).Select(a => new { a.AgentId, a.Name, a.RoleTitle }).ToListAsync();
        var perf = await _db.AgentPerformance.AsNoTracking().ToListAsync();
        var tasks = await _db.Tasks.AsNoTracking().Select(t => new { t.AgentId, t.Status }).ToListAsync();
        var approvals = await _db.ApprovalRequests.AsNoTracking()
            .Select(a => new { a.Id, a.Title, a.ApproverRole, a.Status, a.CreatedAt, a.DecidedAt, caseNumber = a.Execution!.CaseNumber, workflowCode = a.Execution.Workflow!.WorkflowCode })
            .OrderByDescending(a => a.CreatedAt).Take(50).ToListAsync();
        var usage = await _db.ModelUsage.AsNoTracking().GroupBy(u => u.ModelName)
            .Select(g => new { model = g.Key, calls = g.Count(), tokens = g.Sum(x => (long)x.TotalTokens), avgLatencyMs = (long)g.Average(x => (double)x.LatencyMs) }).ToListAsync();

        return Ok(new
        {
            generatedAt = DateTime.UtcNow,
            workflows = wfs.Select(w =>
            {
                var mine = executions.Where(e => e.WorkflowId == w.Id).ToList();
                return new
                {
                    code = w.WorkflowCode, w.Name, total = mine.Count,
                    completed = mine.Count(e => e.Status == "Completed"),
                    open = mine.Count(e => e.Status is "InProgress" or "WaitingApproval" or "WaitingManual" or "Failed"),
                    rejected = mine.Count(e => e.Status == "Rejected"),
                    steps = w.Steps.Count
                };
            }),
            agents = agents.Select(a => new
            {
                a.AgentId, a.Name, a.RoleTitle,
                completed = tasks.Count(t => t.AgentId == a.AgentId && t.Status == "Completed"),
                failed = tasks.Count(t => t.AgentId == a.AgentId && t.Status == "Failed"),
                waiting = tasks.Count(t => t.AgentId == a.AgentId && (t.Status == "WaitingManual" || t.Status == "WaitingApproval" || t.Status == "Pending")),
                tasksCompleted = perf.Where(p => p.AgentId == a.AgentId).Sum(p => p.TasksCompleted),
                tasksFailed = perf.Where(p => p.AgentId == a.AgentId).Sum(p => p.TasksFailed),
                successRate = perf.Where(p => p.AgentId == a.AgentId).Sum(p => p.TasksCompleted) + perf.Where(p => p.AgentId == a.AgentId).Sum(p => p.TasksFailed) is var total && total > 0
                    ? Math.Round((double)perf.Where(p => p.AgentId == a.AgentId).Sum(p => p.TasksCompleted) / total * 100, 1) : (double?)null,
                totalTokens = perf.Where(p => p.AgentId == a.AgentId).Sum(p => p.TotalTokens)
            }),
            approvals,
            modelUsage = usage,
            totals = new
            {
                cases = executions.Count,
                completed = executions.Count(e => e.Status == "Completed"),
                open = executions.Count(e => e.Status is "InProgress" or "WaitingApproval" or "WaitingManual" or "Failed"),
                pendingApprovals = approvals.Count(a => a.Status == "Pending")
            }
        });
    }

    [HttpGet("audit")]
    public async Task<IActionResult> Audit([FromQuery] int take = 100)
    {
        if (!User.HasPermission("audit.view")) return Forbid();
        take = Math.Clamp(take, 1, 500);
        var logs = await _db.AuditLogs.AsNoTracking().OrderByDescending(a => a.CreatedAt).Take(take)
            .Select(a => new { a.Id, a.UserId, a.Action, a.EntityType, a.EntityId, a.DetailJson, a.IpAddress, a.CreatedAt }).ToListAsync();
        var errors = await _db.ErrorLogs.AsNoTracking().OrderByDescending(e => e.CreatedAt).Take(50)
            .Select(e => new { e.Id, e.Source, e.Message, e.Path, e.CreatedAt }).ToListAsync();
        return Ok(new { audit = logs, errors });
    }
}

[ApiController]
[Route("api/settings")]
[Authorize]
public class SettingsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly QwenClient _qwen;
    private readonly VoiceService _voice;
    public SettingsController(AppDbContext db, QwenClient qwen, VoiceService voice) { _db = db; _qwen = qwen; _voice = voice; }

    [HttpGet]
    public async Task<IActionResult> Get()
    {
        if (!User.HasPermission("settings.view")) return Forbid();
        var id = User.UserId();
        var user = await _db.Users.AsNoTracking().Include(u => u.UserRoles).ThenInclude(ur => ur.Role).FirstOrDefaultAsync(u => u.Id == id);
        if (user == null) return Unauthorized();
        var roles = user.UserRoles.Select(ur => ur.Role!.RoleCode).ToList();
        var canManage = User.HasPermission("settings.manage");
        return Ok(new
        {
            account = new
            {
                user!.Username, user.DisplayName, user.Email, roles,
                roleTitles = user.UserRoles.Select(ur => ur.Role!.Title).ToList(),
                permissions = roles.SelectMany(DbSeeder.PermissionsFor).Distinct().ToList(),
                user.LastLoginAt
            },
            system = new
            {
                database = "Choi_AI_Operations",
                qwen = new { configured = _qwen.Options.Enabled && !string.IsNullOrWhiteSpace(_qwen.Options.BaseUrl), model = _qwen.Options.Model, endpoint = canManage ? _qwen.Options.BaseUrl : null },
                voice = new { sttConfigured = _voice.SttConfigured, ttsConfigured = _voice.TtsConfigured },
                workflows = await _db.Workflows.CountAsync(),
                agents = await _db.AIAgents.CountAsync(),
                users = await _db.Users.CountAsync()
            },
            users = canManage ? await _db.Users.AsNoTracking().Select(u => new
            {
                u.Id, u.Username, u.DisplayName, u.Email, u.IsActive, u.LastLoginAt,
                roles = u.UserRoles.Select(ur => ur.Role!.RoleCode)
            }).ToListAsync() : null
        });
    }

    [HttpGet("health")]
    [AllowAnonymous]
    public async Task<IActionResult> Health()
    {
        var dbOk = false;
        try { dbOk = await _db.Database.CanConnectAsync(); } catch { }
        return Ok(new
        {
            status = dbOk ? "ok" : "degraded",
            database = dbOk,
            qwenConfigured = _qwen.Options.Enabled && !string.IsNullOrWhiteSpace(_qwen.Options.BaseUrl),
            sttConfigured = _voice.SttConfigured,
            ttsConfigured = _voice.TtsConfigured,
            timeUtc = DateTime.UtcNow
        });
    }
}
