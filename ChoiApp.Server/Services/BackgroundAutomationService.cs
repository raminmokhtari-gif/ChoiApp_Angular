using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Services;

public class BackgroundAutomationService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<BackgroundAutomationService> _log;

    public BackgroundAutomationService(IServiceScopeFactory scopeFactory, ILogger<BackgroundAutomationService> log)
    {
        _scopeFactory = scopeFactory;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Wait briefly on startup so DB migrations/seeding complete first.
        await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunScheduledAssignmentsAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "BackgroundAutomationService cycle error.");
            }

            await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
        }
    }

    private async Task RunScheduledAssignmentsAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (!await db.Database.CanConnectAsync(ct)) return;

        var scheduled = await db.UserWorkflowAssignments
            .Include(a => a.Workflow)
            .Where(a => a.IsActive && a.TriggerType == "Scheduled")
            .ToListAsync(ct);

        foreach (var assign in scheduled)
        {
            if (assign.Workflow == null || !assign.Workflow.IsActive) continue;

            // Prevent duplicate active execution for the same user + workflow.
            var hasActive = await db.WorkflowExecutions.AnyAsync(e =>
                e.WorkflowId == assign.WorkflowId &&
                e.StartedByUserId == assign.UserId &&
                (e.Status == "InProgress" || e.Status == "WaitingApproval" || e.Status == "WaitingManual"), ct);

            if (hasActive) continue;

            var now = DateTime.UtcNow;
            var exec = new WorkflowExecution
            {
                WorkflowId = assign.WorkflowId,
                CaseNumber = $"AUTO-{now:yyyyMMddHHmmss}-{assign.WorkflowId}",
                StartedByUserId = assign.UserId,
                Status = "InProgress",
                CurrentStepOrder = 1,
                StartedAt = now,
                UpdatedAt = now
            };
            db.WorkflowExecutions.Add(exec);
            db.AuditLogs.Add(new AuditLog
            {
                UserId = assign.UserId,
                Action = "background.workflow.started",
                EntityType = "WorkflowExecution",
                EntityId = exec.CaseNumber,
                DetailJson = $"{{\"workflowId\":{assign.WorkflowId}}}",
                CreatedAt = now
            });
            await db.SaveChangesAsync(ct);
        }
    }
}
