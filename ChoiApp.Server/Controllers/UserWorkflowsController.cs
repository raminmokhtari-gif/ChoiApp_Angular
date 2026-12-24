using System.Security.Claims;
using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using ChoiApp.Server.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Controllers;

[ApiController]
[Route("api/user-workflows")]
[Authorize]
public class UserWorkflowsController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    public UserWorkflowsController(AppDbContext db, AuditService audit)
    {
        _db = db; _audit = audit;
    }

    private Guid? CurrentUserId() =>
        User.FindFirstValue(ClaimTypes.NameIdentifier) is string s && Guid.TryParse(s, out var g) ? g : null;

    [HttpGet]
    public async Task<IActionResult> ListMyWorkflows(CancellationToken ct)
    {
        var uid = CurrentUserId();
        if (uid == null) return Unauthorized();

        var assignments = await _db.UserWorkflowAssignments
            .Include(a => a.Workflow)
            .Where(a => a.UserId == uid)
            .OrderByDescending(a => a.AssignedAt)
            .ToListAsync(ct);

        return Ok(assignments.Select(a => new
        {
            a.Id,
            a.WorkflowId,
            workflowCode = a.Workflow?.WorkflowCode,
            workflowName = a.Workflow?.Name,
            a.AssignedAgentRefId,
            a.TriggerType,
            a.ScheduleCron,
            a.IsActive,
            a.AssignedAt
        }));
    }

    [HttpPost]
    public async Task<IActionResult> AssignWorkflow([FromBody] UserWorkflowAssignment dto, CancellationToken ct)
    {
        var uid = CurrentUserId();
        if (uid == null) return Unauthorized();

        var existing = await _db.UserWorkflowAssignments
            .FirstOrDefaultAsync(a => a.UserId == uid && a.WorkflowId == dto.WorkflowId, ct);

        if (existing == null)
        {
            existing = new UserWorkflowAssignment
            {
                UserId = uid.Value,
                WorkflowId = dto.WorkflowId,
                AssignedAt = DateTime.UtcNow
            };
            _db.UserWorkflowAssignments.Add(existing);
        }

        existing.AssignedAgentRefId = dto.AssignedAgentRefId;
        existing.TriggerType = string.IsNullOrWhiteSpace(dto.TriggerType) ? "Manual" : dto.TriggerType;
        existing.ScheduleCron = dto.ScheduleCron;
        existing.CustomConfigJson = dto.CustomConfigJson;
        existing.IsActive = dto.IsActive;

        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(uid, "UserWorkflowAssigned", "UserWorkflowAssignment", existing.Id.ToString(), new { dto.WorkflowId, existing.TriggerType });
        return Ok(existing);
    }
}
