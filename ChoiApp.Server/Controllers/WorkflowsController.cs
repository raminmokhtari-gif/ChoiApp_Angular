using ChoiApp.Server.Data;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/workflows")]
[Authorize]
public class WorkflowsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly WorkflowEngine _engine;

    public WorkflowsController(AppDbContext db, WorkflowEngine engine)
    {
        _db = db; _engine = engine;
    }

    [HttpGet]
    public async Task<IActionResult> List()
    {
        if (!User.HasPermission("workflows.view")) return Forbid();
        var wfs = await _db.Workflows.OrderBy(w => w.WorkflowCode)
            .Include(w => w.Steps)
            .Select(w => new
            {
                w.Id, w.WorkflowCode, w.Name, w.Description, w.OwnerRole, w.IsActive,
                steps = w.Steps.OrderBy(s => s.StepOrder).Select(s => new { s.Id, s.StepOrder, s.StepKey, s.Name, s.Kind, s.AgentId, s.ApproverRole, s.TaskDescription, s.OutputKey }).ToList()
            }).ToListAsync();
        var cases = await _db.WorkflowExecutions.ToListAsync();
        var result = wfs.Select(w =>
        {
            var mine = cases.Where(c => c.WorkflowId == w.Id).OrderByDescending(c => c.UpdatedAt).ToList();
            var latest = mine.FirstOrDefault();
            var open = mine.Count(c => c.Status is "InProgress" or "WaitingApproval" or "WaitingManual" or "Failed");
            var done = mine.Count(c => c.Status == "Completed");
            var wfSteps = w.steps;
            double progress = 0;
            if (latest != null && wfSteps.Count > 0)
            {
                var completedSteps = latest.Status == "Completed" ? wfSteps.Count : wfSteps.Count(s => s.StepOrder < latest.CurrentStepOrder);
                progress = Math.Round((double)completedSteps / wfSteps.Count * 100);
            }
            return new
            {
                w.Id, w.WorkflowCode, w.Name, w.Description, w.OwnerRole, w.IsActive, w.steps,
                openCases = open, completedCases = done, totalCases = mine.Count,
                latestCase = latest == null ? null : new { latest.Id, latest.CaseNumber, latest.Status, latest.CurrentStepOrder, latest.UpdatedAt },
                progress
            };
        });
        return Ok(result);
    }

    [HttpGet("{code}")]
    public async Task<IActionResult> Get(string code)
    {
        if (!User.HasPermission("workflows.view")) return Forbid();
        var w = await _db.Workflows.Include(x => x.Steps).ThenInclude(s => s.AgentMappings).FirstOrDefaultAsync(x => x.WorkflowCode == code);
        if (w == null) return NotFound(new { error = "Workflow was not found." });
        return Ok(new
        {
            w.Id, w.WorkflowCode, w.Name, w.Description, w.OwnerRole, w.IsActive,
            steps = w.Steps.OrderBy(s => s.StepOrder).Select(s => new
            {
                s.Id, s.StepOrder, s.StepKey, s.Name, s.Kind, s.AgentId, s.ApproverRole, s.TaskDescription, s.InputContractJson, s.OutputKey,
                agents = s.AgentMappings.Select(m => m.AgentId)
            })
        });
    }
}

[ApiController]
[Route("api/cases")]
[Authorize]
public class CasesController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly WorkflowEngine _engine;

    public CasesController(AppDbContext db, WorkflowEngine engine)
    {
        _db = db; _engine = engine;
    }

    public record StartCaseRequest(string? WorkflowCode, string? InputsJson, string? Inputs, int? CustomerId);

    [HttpPost]
    public async Task<IActionResult> Start([FromBody] StartCaseRequest req)
    {
        if (!User.HasPermission("workflows.run")) return Forbid();
        if (string.IsNullOrWhiteSpace(req.WorkflowCode)) return BadRequest(new { error = "Choose a workflow." });
        var inputsJson = !string.IsNullOrWhiteSpace(req.InputsJson) ? req.InputsJson! :
            req.Inputs != null ? System.Text.Json.JsonSerializer.Serialize(req.Inputs) : "{}";
        var exec = await _engine.StartAsync(req.WorkflowCode!, inputsJson, req.CustomerId, User.UserId()!.Value);
        return Ok(await LoadDetailAsync(exec.Id));
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] int? workflowId, [FromQuery] int? customerId)
    {
        if (!User.HasPermission("workflows.view")) return Forbid();
        var q = _db.WorkflowExecutions.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status)) q = q.Where(e => e.Status == status);
        if (workflowId.HasValue) q = q.Where(e => e.WorkflowId == workflowId.Value);
        if (customerId.HasValue) q = q.Where(e => e.CustomerId == customerId.Value);
        var list = await q.OrderByDescending(e => e.UpdatedAt).Take(200).Select(e => new
        {
            e.Id, e.CaseNumber, e.Status, e.CurrentStepOrder, e.InputsJson, createdAt = e.StartedAt, e.UpdatedAt, e.CompletedAt,
            workflowCode = e.Workflow!.WorkflowCode, workflowName = e.Workflow.Name,
            totalSteps = e.Workflow.Steps.Count,
            customerId = e.CustomerId, customerName = e.Customer != null ? e.Customer.Name : null,
            startedBy = e.StartedBy != null ? e.StartedBy.DisplayName : null,
            pendingApprovalId = e.ApprovalRequests.Where(a => a.Status == "Pending").Select(a => (Guid?)a.Id).FirstOrDefault(),
            pendingApprovalRole = e.ApprovalRequests.Where(a => a.Status == "Pending").Select(a => a.ApproverRole).FirstOrDefault()
        }).ToListAsync();
        return Ok(list);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        if (!User.HasPermission("workflows.view")) return Forbid();
        var detail = await LoadDetailAsync(id);
        return detail == null ? NotFound(new { error = "Case was not found." }) : Ok(detail);
    }

    [HttpPost("{id:guid}/manual")]
    public async Task<IActionResult> CompleteManual(Guid id, [FromBody] ManualRequest req)
    {
        if (!User.HasPermission("workflows.run")) return Forbid();
        await _engine.CompleteManualAsync(id, req.Note, req.Title, User.UserId()!.Value);
        return Ok(await LoadDetailAsync(id));
    }

    public record ManualRequest(string? Note, string? Title);

    [HttpPost("{id:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid id)
    {
        if (!User.HasPermission("operations.manage")) return Forbid();
        await _engine.CancelAsync(id, User.UserId()!.Value);
        return Ok(await LoadDetailAsync(id));
    }

    [HttpPost("tasks/{taskId:guid}/assign")]
    public async Task<IActionResult> Assign(Guid taskId, [FromBody] AssignRequest req)
    {
        if (!User.HasPermission("operations.manage")) return Forbid();
        var a = await _engine.AssignAsync(taskId, req.AssigneeUserId, req.AgentId, req.Notes, User.UserId()!.Value);
        return Ok(new { id = a.Id, taskId = a.TaskId, a.AssigneeUserId, a.AgentId, a.Notes, a.AssignedAt });
    }

    public record AssignRequest(Guid? AssigneeUserId, string? AgentId, string? Notes);

    private async Task<object?> LoadDetailAsync(Guid id)
    {
        var e = await _db.WorkflowExecutions.AsNoTracking()
            .Include(x => x.Workflow).ThenInclude(w => w!.Steps)
            .Include(x => x.Customer)
            .Include(x => x.Tasks).ThenInclude(t => t.Results)
            .Include(x => x.Tasks).ThenInclude(t => t.Assignments)
            .Include(x => x.ApprovalRequests).ThenInclude(a => a.Decisions).ThenInclude(d => d.DecidedBy)
            .Include(x => x.Evidence).ThenInclude(ev => ev.RecordedBy)
            .FirstOrDefaultAsync(x => x.Id == id);
        if (e == null) return null;
        var steps = e.Workflow!.Steps.OrderBy(s => s.StepOrder).ToList();
        return new
        {
            e.Id, e.CaseNumber, e.Status, e.CurrentStepOrder, e.InputsJson, e.StartedAt, e.UpdatedAt, e.CompletedAt,
            workflowCode = e.Workflow.WorkflowCode, workflowName = e.Workflow.Name,
            customerId = e.CustomerId, customerName = e.Customer?.Name,
            totalSteps = steps.Count,
            progress = e.Status == "Completed" ? 100 : (steps.Count == 0 ? 0 : (int)Math.Round((double)steps.Count(s => s.StepOrder < e.CurrentStepOrder) / steps.Count * 100)),
            steps = steps.Select(s =>
            {
                var t = e.Tasks.FirstOrDefault(x => x.WorkflowStepId == s.Id);
                return new
                {
                    s.Id, s.StepOrder, s.StepKey, s.Name, s.Kind, s.AgentId, s.ApproverRole, s.TaskDescription, s.OutputKey,
                    taskId = t?.Id, status = t?.Status ?? "Pending", t?.OutputJson, t?.StartedAt, t?.CompletedAt,
                    result = t?.Results.OrderByDescending(r => r.CreatedAt).Select(r => r.Summary).FirstOrDefault()
                };
            }),
            approvals = e.ApprovalRequests.OrderBy(a => a.CreatedAt).Select(a => new
            {
                a.Id, a.Title, a.Summary, a.ApproverRole, a.Status, a.CreatedAt, a.DecidedAt,
                decisions = a.Decisions.Select(d => new { d.Decision, d.Comment, d.DecidedAt, by = d.DecidedBy?.DisplayName })
            }),
            evidence = e.Evidence.OrderBy(ev => ev.CreatedAt).Select(ev => new { ev.Id, ev.Title, ev.Content, ev.EvidenceType, ev.CreatedAt, by = ev.RecordedBy?.DisplayName }),
            tasks = e.Tasks.OrderBy(t => t.CreatedAt).Select(t => new { t.Id, t.Title, t.Kind, t.Status, t.AgentId, t.StartedAt, t.CompletedAt, assignee = t.Assignments.OrderByDescending(a => a.AssignedAt).Select(a => new { a.AssigneeUserId, a.AgentId, a.Notes, a.AssignedAt }).FirstOrDefault() })
        };
    }
}

[ApiController]
[Route("api/approvals")]
[Authorize]
public class ApprovalsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly WorkflowEngine _engine;

    public ApprovalsController(AppDbContext db, WorkflowEngine engine)
    {
        _db = db; _engine = engine;
    }

    [HttpGet("pending")]
    public async Task<IActionResult> Pending()
    {
        if (!User.HasPermission("workflows.view")) return Forbid();
        var roles = User.FindAll(System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).ToList();
        var all = await _db.ApprovalRequests.AsNoTracking().Where(a => a.Status == "Pending")
            .OrderBy(a => a.CreatedAt)
            .Select(a => new
            {
                a.Id, a.Title, a.Summary, a.ApproverRole, a.CreatedAt,
                caseId = a.ExecutionId, caseNumber = a.Execution!.CaseNumber,
                workflowCode = a.Execution.Workflow!.WorkflowCode, workflowName = a.Execution.Workflow.Name,
                stepName = a.Step!.Name
            }).ToListAsync();
        return Ok(all.Select(a => new
        {
            a.Id, a.Title, a.Summary, a.ApproverRole, a.CreatedAt, a.caseId, a.caseNumber, a.workflowCode, a.workflowName, a.stepName,
            canDecide = roles.Contains(a.ApproverRole) && User.HasPermission("approvals.decide")
        }));
    }

    public record DecisionRequest(string? Decision, string? Comment);

    [HttpPost("{id:guid}/decision")]
    public async Task<IActionResult> Decide(Guid id, [FromBody] DecisionRequest req)
    {
        if (!User.HasPermission("approvals.decide")) return Forbid();
        var approve = string.Equals(req.Decision, "Approved", StringComparison.OrdinalIgnoreCase) || string.Equals(req.Decision, "approve", StringComparison.OrdinalIgnoreCase);
        var reject = string.Equals(req.Decision, "Rejected", StringComparison.OrdinalIgnoreCase) || string.Equals(req.Decision, "reject", StringComparison.OrdinalIgnoreCase);
        if (!approve && !reject) return BadRequest(new { error = "Decision must be Approved or Rejected." });
        if (reject && string.IsNullOrWhiteSpace(req.Comment)) return BadRequest(new { error = "Add a short reason for the rejection." });
        var roles = User.FindAll(System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).ToList();
        var approval = await _engine.DecideApprovalAsync(id, User.UserId()!.Value, roles, approve, req.Comment);
        return Ok(new { id = approval.Id, approval.Status, approval.DecidedAt });
    }
}
