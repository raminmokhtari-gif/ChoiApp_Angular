using ChoiApp.Server.Data;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/dashboard")]
[Authorize]
public class DashboardController : ControllerBase
{
    private readonly AppDbContext _db;
    public DashboardController(AppDbContext db) { _db = db; }

    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] int days = 30)
    {
        if (!User.HasPermission("dashboard.view")) return Forbid();
        days = days is 7 or 30 or 90 ? days : 30;
        var since = DateTime.UtcNow.AddDays(-days);
        var today = DateTime.UtcNow.Date;

        var executions = await _db.WorkflowExecutions.AsNoTracking()
            .Select(e => new { e.Id, e.Status, e.WorkflowId, e.CurrentStepOrder, e.StartedAt, e.CompletedAt, e.UpdatedAt, e.CaseNumber }).ToListAsync();
        var workflows = await _db.Workflows.AsNoTracking().Include(w => w.Steps).OrderBy(w => w.WorkflowCode).ToListAsync();
        var agents = await _db.AIAgents.AsNoTracking().OrderBy(a => a.AgentId)
            .Select(a => new { a.AgentId, a.Name, a.RoleTitle, a.IsActive, a.ThinkingEnabled }).ToListAsync();

        var openExec = executions.Where(e => e.Status is "InProgress" or "WaitingApproval" or "WaitingManual" or "Failed").ToList();
        var completedToday = executions.Count(e => e.Status == "Completed" && e.CompletedAt >= today);
        var pendingApprovals = await _db.ApprovalRequests.AsNoTracking().Where(a => a.Status == "Pending")
            .Select(a => new { a.Id, a.Title, a.ApproverRole, a.CreatedAt, caseId = a.ExecutionId, caseNumber = a.Execution!.CaseNumber }).ToListAsync();

        var runningAgents = await _db.Tasks.AsNoTracking()
            .Where(t => t.AgentId != null && t.Status == "InProgress").Select(t => t.AgentId!).Distinct().ToListAsync();

        var wfList = workflows.Select(w =>
        {
            var mine = executions.Where(e => e.WorkflowId == w.Id).ToList();
            var latest = mine.OrderByDescending(e => e.UpdatedAt).FirstOrDefault();
            var open = mine.Count(e => e.Status is "InProgress" or "WaitingApproval" or "WaitingManual" or "Failed");
            var done = mine.Count(e => e.Status == "Completed");
            var wfSteps = w.Steps.OrderBy(s => s.StepOrder).ToList();
            var progress = 0;
            if (latest != null && wfSteps.Count > 0)
            {
                var completedSteps = latest.Status == "Completed" ? wfSteps.Count : wfSteps.Count(s => s.StepOrder < latest.CurrentStepOrder);
                progress = (int)Math.Round((double)completedSteps / wfSteps.Count * 100);
            }
            return new
            {
                id = w.WorkflowCode, w.Name, w.Description, steps = wfSteps.Count, openCases = open, completedCases = done,
                latestStatus = latest?.Status, latestCaseId = latest?.Id, latestCaseNumber = latest?.CaseNumber,
                latestUpdatedAt = latest?.UpdatedAt, progress, active = open > 0
            };
        }).ToList();

        // Activity feed
        var activity = await _db.AuditLogs.AsNoTracking().OrderByDescending(a => a.CreatedAt).Take(8)
            .Select(a => new { a.Action, a.EntityType, a.EntityId, a.CreatedAt, a.DetailJson }).ToListAsync();
        var recentTasks = await _db.Tasks.AsNoTracking().Where(t => t.Status == "Completed" || t.Status == "Failed")
            .OrderByDescending(t => t.CompletedAt).Take(6)
            .Select(t => new { t.Title, t.Kind, t.Status, t.AgentId, t.CompletedAt }).ToListAsync();

        // Analytics: task completions per period bucket + case status counts
        var taskDates = await _db.Tasks.AsNoTracking().Where(t => t.CompletedAt != null && t.CompletedAt >= since)
            .Select(t => t.CompletedAt!.Value).ToListAsync();
        var buckets = days == 7 ? 7 : 6;
        var span = (DateTime.UtcNow.Date - since.Date).TotalDays;
        var labels = new List<string>(); var values = new List<int>();
        for (var i = 0; i < buckets; i++)
        {
            var bStart = since.AddDays(span * i / buckets);
            var bEnd = since.AddDays(span * (i + 1) / buckets);
            labels.Add(bStart.ToString("MMM dd"));
            values.Add(taskDates.Count(d => d >= bStart && d < bEnd));
        }

        var completed = executions.Count(e => e.Status == "Completed");
        var inProgress = executions.Count(e => e.Status == "InProgress" || e.Status == "WaitingApproval" || e.Status == "WaitingManual");
        var pending = executions.Count(e => e.Status is "Pending") + executions.Count(e => e.Status == "Rejected" || e.Status == "Failed" || e.Status == "Cancelled");
        var total = Math.Max(1, completed + inProgress + pending);

        return Ok(new
        {
            stats = new
            {
                activeWorkflows = openExec.Count,
                completedToday,
                agentsOnline = agents.Count(a => a.IsActive),
                agentsTotal = agents.Count,
                pendingApprovals = pendingApprovals.Count
            },
            workflows = wfList,
            agents = agents.Select(a => new { a.AgentId, a.Name, a.RoleTitle, a.IsActive, a.ThinkingEnabled, busy = runningAgents.Contains(a.AgentId) }),
            pendingApprovals,
            activity = activity.Select(a => new { a.Action, a.EntityType, a.EntityId, a.CreatedAt }),
            recentTasks,
            analytics = new
            {
                labels, values,
                caseStatus = new
                {
                    completed, inProgress, pending,
                    successRate = (int)Math.Round((double)completed / total * 100)
                }
            }
        });
    }
}
