using System.Text.Json;
using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Services;

public class WorkflowException : Exception
{
    public int StatusCode { get; }
    public WorkflowException(string message, int statusCode = 400) : base(message) { StatusCode = statusCode; }
}

public class WorkflowEngine
{
    private readonly AppDbContext _db;
    private readonly QwenClient _qwen;
    private readonly AuditService _audit;
    private readonly ILogger<WorkflowEngine> _log;

    public WorkflowEngine(AppDbContext db, QwenClient qwen, AuditService audit, ILogger<WorkflowEngine> log)
    {
        _db = db; _qwen = qwen; _audit = audit; _log = log;
    }

    public async Task<WorkflowExecution> StartAsync(string workflowCode, string inputsJson, int? customerId, Guid userId, CancellationToken ct = default)
    {
        var wf = await _db.Workflows.Include(w => w.Steps).FirstOrDefaultAsync(w => w.WorkflowCode == workflowCode, ct)
            ?? throw new WorkflowException($"Workflow {workflowCode} was not found.", 404);
        if (!wf.IsActive) throw new WorkflowException("This workflow is not active.", 400);

        // Validate inputs JSON is an object.
        ValidateObject(inputsJson, out _);

        var customer = customerId.HasValue ? await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId.Value, ct) : null;
        if (customerId.HasValue && customer == null) throw new WorkflowException("Customer was not found.", 404);

        var exec = new WorkflowExecution
        {
            CaseNumber = $"CASE-{DateTime.UtcNow:yyyyMMdd}-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}",
            WorkflowId = wf.Id,
            CustomerId = customerId,
            StartedByUserId = userId,
            Status = "InProgress",
            CurrentStepOrder = wf.Steps.Min(s => s.StepOrder),
            InputsJson = inputsJson,
            StartedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.WorkflowExecutions.Add(exec);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(userId, "workflow.start", "WorkflowExecution", exec.Id.ToString(), new { wf.WorkflowCode, exec.CaseNumber });

        await AdvanceAsync(exec, userId, ct);
        return exec;
    }

    /// <summary>Runs agent/fee steps from CurrentStepOrder until a step waits for a human or all steps are done.</summary>
    public async Task AdvanceAsync(WorkflowExecution exec, Guid userId, CancellationToken ct = default)
    {
        var steps = await _db.WorkflowSteps.Where(s => s.WorkflowId == exec.WorkflowId && s.IsActive).OrderBy(s => s.StepOrder).ToListAsync(ct);
        if (steps.Count == 0) { exec.Status = "Completed"; exec.CompletedAt = DateTime.UtcNow; await _db.SaveChangesAsync(ct); return; }

        exec.Status = "InProgress";
        exec.UpdatedAt = DateTime.UtcNow;

        foreach (var step in steps.Where(s => s.StepOrder >= exec.CurrentStepOrder))
        {
            var task = await _db.Tasks.FirstOrDefaultAsync(t => t.ExecutionId == exec.Id && t.WorkflowStepId == step.Id, ct);
            if (task == null)
            {
                task = new TaskItem
                {
                    ExecutionId = exec.Id, WorkflowStepId = step.Id, AgentId = step.AgentId,
                    Title = step.Name, Kind = step.Kind, Status = "Pending",
                    AssignedToUserId = step.Kind == "approval" || step.Kind == "manual" ? null : null,
                    InputJson = step.InputContractJson, CreatedAt = DateTime.UtcNow
                };
                _db.Tasks.Add(task);
                await _db.SaveChangesAsync(ct);
            }

            if (step.Kind == "approval")
            {
                task.Status = "WaitingApproval";
                exec.Status = "WaitingApproval";
                exec.CurrentStepOrder = step.StepOrder;
                if (!await _db.ApprovalRequests.AnyAsync(a => a.TaskId == task.Id, ct))
                {
                    _db.ApprovalRequests.Add(new ApprovalRequest
                    {
                        ExecutionId = exec.Id, TaskId = task.Id, WorkflowStepId = step.Id,
                        ApproverRole = string.IsNullOrWhiteSpace(step.ApproverRole) ? "CEO" : step.ApproverRole!,
                        Title = $"{exec.CaseNumber} · {step.Name}",
                        Summary = step.TaskDescription,
                        Status = "Pending", CreatedAt = DateTime.UtcNow
                    });
                }
                await _db.SaveChangesAsync(ct);
                return;
            }

            if (step.Kind == "manual")
            {
                task.Status = "WaitingManual";
                exec.Status = "WaitingManual";
                exec.CurrentStepOrder = step.StepOrder;
                await _db.SaveChangesAsync(ct);
                return;
            }

            if (step.Kind == "fee")
            {
                var fee = TryComputeFee(exec.InputsJson, out var feeNote);
                if (fee == null)
                {
                    task.Status = "WaitingManual";
                    exec.Status = "WaitingManual";
                    exec.CurrentStepOrder = step.StepOrder;
                    await _db.SaveChangesAsync(ct);
                    return;
                }
                task.Status = "Completed";
                task.StartedAt = DateTime.UtcNow;
                task.OutputJson = fee;
                task.CompletedAt = DateTime.UtcNow;
                _db.TaskResults.Add(new TaskResult { TaskId = task.Id, ResultJson = fee, Summary = feeNote, CreatedAt = DateTime.UtcNow });
                _db.TaskExecutionLogs.Add(new TaskExecutionLog { TaskId = task.Id, Level = "Info", Message = "Fee computed from case inputs.", CreatedAt = DateTime.UtcNow });
                await _db.SaveChangesAsync(ct);
                continue;
            }

            // kind == "agent"
            await ExecuteAgentStepAsync(exec, step, task, userId, ct);
            if (exec.Status == "Failed") return;
        }

        exec.Status = "Completed";
        exec.CompletedAt = DateTime.UtcNow;
        exec.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(userId, "workflow.complete", "WorkflowExecution", exec.Id.ToString(), new { exec.CaseNumber });
    }

    private async Task ExecuteAgentStepAsync(WorkflowExecution exec, WorkflowStep step, TaskItem task, Guid userId, CancellationToken ct)
    {
        var agent = await _db.AIAgents.FirstOrDefaultAsync(a => a.AgentId == step.AgentId, ct);
        if (agent == null || !agent.IsActive)
        {
            await FailTaskAsync(exec, task, $"Agent {step.AgentId} is not available for step '{step.Name}'.", userId, ct);
            return;
        }

        task.Status = "InProgress";
        task.StartedAt = DateTime.UtcNow;
        task.AssignedToUserId ??= null;
        exec.CurrentStepOrder = step.StepOrder;
        await _db.SaveChangesAsync(ct);

        var priorOutputs = await (
            from t in _db.Tasks
            join s in _db.WorkflowSteps on t.WorkflowStepId equals s.Id
            join r in _db.TaskResults on t.Id equals r.TaskId
            where t.ExecutionId == exec.Id && t.Id != task.Id && t.Status == "Completed"
            orderby s.StepOrder
            select new { Step = s.Name, s.OutputKey, r.ResultJson }
        ).ToListAsync(ct);

        var ctx = new System.Text.StringBuilder();
        ctx.AppendLine($"Workflow case: {exec.CaseNumber}");
        ctx.AppendLine($"Current step: {step.StepKey} - {step.Name}");
        if (!string.IsNullOrWhiteSpace(step.TaskDescription)) ctx.AppendLine($"Task: {step.TaskDescription}");
        if (!string.IsNullOrWhiteSpace(step.InputContractJson)) ctx.AppendLine($"Input contract: {step.InputContractJson}");
        if (!string.IsNullOrWhiteSpace(step.OutputKey)) ctx.AppendLine($"Output key: {step.OutputKey}");
        ctx.AppendLine();
        ctx.AppendLine("Case inputs (JSON):");
        ctx.AppendLine(exec.InputsJson);
        if (priorOutputs.Count > 0)
        {
            ctx.AppendLine();
            ctx.AppendLine("Prior completed step outputs:");
            foreach (var p in priorOutputs)
                ctx.AppendLine($"- [{p.OutputKey ?? p.Step}] {Truncate(p.ResultJson, 4000)}");
        }
        ctx.AppendLine();
        ctx.AppendLine("Produce the output for this step only. Follow your system instructions.");

        var modelCfg = await _db.AgentModelConfigurations.FirstOrDefaultAsync(m => m.AgentRefId == agent.Id && m.IsActive, ct);
        try
        {
            var result = await _qwen.ChatAsync(new QwenRequest
            {
                AgentId = agent.AgentId,
                UserId = userId,
                TaskId = task.Id,
                Think = agent.ThinkingEnabled,
                Temperature = modelCfg?.Temperature ?? 0.3,
                TopP = modelCfg?.TopP ?? 0.9,
                MaxTokens = modelCfg?.MaxTokens ?? 1024,
                ThinkingBudget = modelCfg?.ThinkingBudget ?? (agent.ThinkingEnabled ? 2048 : 0),
                ContextWindow = 8192,
                Messages = new List<QwenMessage>
                {
                    new() { Role = "system", Content = agent.SystemInstructions },
                    new() { Role = "user", Content = ctx.ToString() }
                }
            }, ct);

            var output = JsonSerializer.Serialize(new
            {
                output_key = step.OutputKey,
                agent_id = agent.AgentId,
                content = result.Content,
                model = result.Model,
                tokens = result.PromptTokens + result.CompletionTokens,
                duration_ms = result.DurationMs,
                thinking_used = agent.ThinkingEnabled
            });
            task.OutputJson = output;
            task.Status = "Completed";
            task.CompletedAt = DateTime.UtcNow;
            _db.TaskResults.Add(new TaskResult
            {
                TaskId = task.Id, ResultJson = output,
                Summary = Truncate(result.Content, 500),
                ModelName = result.Model,
                TokensUsed = result.PromptTokens + result.CompletionTokens,
                CreatedAt = DateTime.UtcNow
            });
            _db.TaskExecutionLogs.Add(new TaskExecutionLog { TaskId = task.Id, Level = "Info", Message = $"Agent {agent.AgentId} completed step with model {result.Model}.", CreatedAt = DateTime.UtcNow });
            await UpsertPerformanceAsync(agent.AgentId, true, result.PromptTokens + result.CompletionTokens, result.DurationMs, ct);
            await _db.SaveChangesAsync(ct);

            // Next step order
            var next = await _db.WorkflowSteps.Where(s => s.WorkflowId == exec.WorkflowId && s.IsActive && s.StepOrder > step.StepOrder).OrderBy(s => s.StepOrder).Select(s => (int?)s.StepOrder).FirstOrDefaultAsync(ct);
            exec.CurrentStepOrder = next ?? step.StepOrder + 1;
            await _db.SaveChangesAsync(ct);
        }
        catch (QwenUnavailableException ex)
        {
            await FailTaskAsync(exec, task, ex.Message, userId, ct);
        }
    }

    private async Task FailTaskAsync(WorkflowExecution exec, TaskItem task, string error, Guid userId, CancellationToken ct)
    {
        task.Status = "Failed";
        task.CompletedAt = DateTime.UtcNow;
        task.OutputJson = JsonSerializer.Serialize(new { error });
        exec.Status = "Failed";
        exec.UpdatedAt = DateTime.UtcNow;
        _db.TaskExecutionLogs.Add(new TaskExecutionLog { TaskId = task.Id, Level = "Error", Message = error, CreatedAt = DateTime.UtcNow });
        if (!string.IsNullOrWhiteSpace(task.AgentId))
            await UpsertPerformanceAsync(task.AgentId!, false, 0, 0, ct, save: false);
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(userId, "workflow.failed", "WorkflowExecution", exec.Id.ToString(), new { exec.CaseNumber, error });
    }

    /// <summary>Human decides an approval gate. Approver role must match the gate role.</summary>
    public async Task<ApprovalRequest> DecideApprovalAsync(Guid approvalId, Guid userId, IEnumerable<string> userRoles, bool approve, string? comment, CancellationToken ct = default)
    {
        var approval = await _db.ApprovalRequests
            .Include(a => a.Decisions)
            .Include(a => a.Execution).ThenInclude(e => e!.Tasks)
            .FirstOrDefaultAsync(a => a.Id == approvalId, ct)
            ?? throw new WorkflowException("Approval request was not found.", 404);

        if (approval.Status != "Pending") throw new WorkflowException("This approval request is already decided.", 409);
        if (!userRoles.Contains(approval.ApproverRole))
            throw new WorkflowException($"This gate needs the {approval.ApproverRole} role to decide. Your roles do not include {approval.ApproverRole}.", 403);

        var exec = approval.Execution!;
        if (exec.Status != "WaitingApproval") throw new WorkflowException("This case is not waiting for approval.", 409);

        var task = exec.Tasks.FirstOrDefault(t => t.Id == approval.TaskId) ?? await _db.Tasks.FirstAsync(t => t.Id == approval.TaskId, ct);
        var now = DateTime.UtcNow;
        approval.Status = approve ? "Approved" : "Rejected";
        approval.DecidedAt = now;
        _db.ApprovalDecisions.Add(new ApprovalDecision
        {
            ApprovalRequestId = approval.Id, DecidedByUserId = userId,
            Decision = approve ? "Approved" : "Rejected", Comment = comment, DecidedAt = now
        });
        _db.TaskExecutionLogs.Add(new TaskExecutionLog { TaskId = task.Id, Level = "Info", Message = approve ? "Approval gate approved by a human." : "Approval gate rejected by a human.", CreatedAt = now });

        if (approve)
        {
            task.Status = "Completed";
            task.CompletedAt = now;
            exec.CurrentStepOrder++;
            await _db.SaveChangesAsync(ct);
            await _audit.WriteAsync(userId, "approval.approved", "ApprovalRequest", approval.Id.ToString(), new { exec.CaseNumber, approval.Title, comment });
            await AdvanceAsync(exec, userId, ct);
        }
        else
        {
            task.Status = "Rejected";
            task.CompletedAt = now;
            exec.Status = "Rejected";
            exec.UpdatedAt = now;
            await _db.SaveChangesAsync(ct);
            await _audit.WriteAsync(userId, "approval.rejected", "ApprovalRequest", approval.Id.ToString(), new { exec.CaseNumber, approval.Title, comment });
        }
        return approval;
    }

    /// <summary>Completes a manual step (or a fee step that lacks fee inputs) and records user evidence.</summary>
    public async Task<WorkflowExecution> CompleteManualAsync(Guid executionId, string? note, string? title, Guid userId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(note)) throw new WorkflowException("A note is needed to complete a manual step.", 400);
        if (note.Length > 12000) throw new WorkflowException("The note is too long. Keep it under 12000 characters.", 400);

        var exec = await _db.WorkflowExecutions.Include(e => e.Tasks).FirstOrDefaultAsync(e => e.Id == executionId, ct)
            ?? throw new WorkflowException("Case was not found.", 404);
        if (exec.Status != "WaitingManual") throw new WorkflowException("This case is not waiting for a manual step.", 409);

        var task = exec.Tasks.FirstOrDefault(t => t.WorkflowStepId != 0 && t.Status == "WaitingManual")
                   ?? throw new WorkflowException("No manual step is waiting.", 409);
        var step = await _db.WorkflowSteps.FirstAsync(s => s.Id == task.WorkflowStepId, ct);
        var now = DateTime.UtcNow;

        _db.EvidenceRecords.Add(new EvidenceRecord
        {
            ExecutionId = exec.Id, TaskId = task.Id, WorkflowStepId = step.Id,
            RecordedByUserId = userId, EvidenceType = "USER_RECORDED_NOT_INDEPENDENTLY_VERIFIED",
            Title = string.IsNullOrWhiteSpace(title) ? step.Name : title!, Content = note, CreatedAt = now
        });
        var output = JsonSerializer.Serialize(new { output_key = step.OutputKey, manual_complete = true, note, formal_acceptance = false });
        task.OutputJson = output;
        task.Status = "Completed";
        task.CompletedAt = now;
        task.AssignedToUserId = userId;
        _db.TaskResults.Add(new TaskResult { TaskId = task.Id, ResultJson = output, Summary = Truncate(note, 500), CreatedAt = now });
        _db.TaskExecutionLogs.Add(new TaskExecutionLog { TaskId = task.Id, Level = "Info", Message = "Manual step completed by a human. Not formal acceptance.", CreatedAt = now });
        exec.CurrentStepOrder = step.StepOrder + 1;
        exec.Status = "InProgress";
        exec.UpdatedAt = now;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(userId, "manual.complete", "WorkflowExecution", exec.Id.ToString(), new { exec.CaseNumber, step = step.StepKey });
        await AdvanceAsync(exec, userId, ct);
        return exec;
    }

    public async Task<TaskAssignment> AssignAsync(Guid taskId, Guid? assigneeUserId, string? agentId, string? notes, Guid byUserId, CancellationToken ct = default)
    {
        var task = await _db.Tasks.FirstOrDefaultAsync(t => t.Id == taskId, ct) ?? throw new WorkflowException("Task was not found.", 404);
        if (assigneeUserId.HasValue && !await _db.Users.AnyAsync(u => u.Id == assigneeUserId.Value && u.IsActive, ct))
            throw new WorkflowException("Assignee user was not found.", 404);
        if (!string.IsNullOrWhiteSpace(agentId) && !await _db.AIAgents.AnyAsync(a => a.AgentId == agentId, ct))
            throw new WorkflowException("Agent was not found.", 404);
        if (!assigneeUserId.HasValue && string.IsNullOrWhiteSpace(agentId)) throw new WorkflowException("Give a user or an agent to assign.", 400);
        var assignment = new TaskAssignment
        {
            TaskId = task.Id, AssigneeUserId = assigneeUserId, AgentId = agentId,
            AssignedByUserId = byUserId, Notes = notes, AssignedAt = DateTime.UtcNow
        };
        _db.TaskAssignments.Add(assignment);
        if (assigneeUserId.HasValue && task.Kind is "manual" or "approval") task.AssignedToUserId = assigneeUserId;
        _db.TaskExecutionLogs.Add(new TaskExecutionLog { TaskId = task.Id, Level = "Info", Message = "Task reassigned.", CreatedAt = DateTime.UtcNow });
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(byUserId, "task.assign", "TaskItem", task.Id.ToString(), new { assigneeUserId, agentId, notes });
        return assignment;
    }

    public async Task CancelAsync(Guid executionId, Guid userId, CancellationToken ct = default)
    {
        var exec = await _db.WorkflowExecutions.Include(e => e.Tasks).FirstOrDefaultAsync(e => e.Id == executionId, ct)
            ?? throw new WorkflowException("Case was not found.", 404);
        if (exec.Status is "Completed" or "Rejected" or "Cancelled") throw new WorkflowException("This case is already closed.", 409);
        foreach (var t in exec.Tasks.Where(t => t.Status is "Pending" or "InProgress" or "WaitingApproval" or "WaitingManual"))
            t.Status = "Cancelled";
        foreach (var a in await _db.ApprovalRequests.Where(a => a.ExecutionId == exec.Id && a.Status == "Pending").ToListAsync(ct))
        {
            a.Status = "Cancelled";
            a.DecidedAt = DateTime.UtcNow;
        }
        exec.Status = "Cancelled";
        exec.UpdatedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(userId, "workflow.cancel", "WorkflowExecution", exec.Id.ToString(), new { exec.CaseNumber });
    }

    private async Task UpsertPerformanceAsync(string agentId, bool success, int tokens, long latency, CancellationToken ct, bool save = true)
    {
        var start = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var end = start.AddMonths(1);
        var perf = await _db.AgentPerformance.FirstOrDefaultAsync(p => p.AgentId == agentId && p.PeriodStart == start, ct);
        if (perf == null)
        {
            perf = new AgentPerformance { AgentId = agentId, PeriodStart = start, PeriodEnd = end };
            _db.AgentPerformance.Add(perf);
        }
        if (success) perf.TasksCompleted++; else perf.TasksFailed++;
        perf.TotalTokens += tokens;
        perf.TotalLatencyMs += latency;
        var total = perf.TasksCompleted + perf.TasksFailed;
        perf.SuccessRate = total == 0 ? 0 : Math.Round((double)perf.TasksCompleted / total * 100, 1);
        perf.UpdatedAt = DateTime.UtcNow;
        if (save) await _db.SaveChangesAsync(ct);
    }

    public static string? TryComputeFee(string inputsJson, out string note)
    {
        note = "";
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(inputsJson) ? "{}" : inputsJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!TryGetNumber(root, out var percent, "fee_percent", "success_fee_percent", "feePercent")) return null;
            if (!TryGetNumber(root, out var value, "trade_value", "contract_value", "invoice_value", "order_value", "shipment_value")) return null;
            if (percent < 0 || value < 0) return null;
            var fee = Math.Round(value * percent / 100m, 2);
            note = $"Explicit fee: {percent}% of {value} = {fee}";
            return JsonSerializer.Serialize(new { fee_percent = percent, base_value = value, fee_amount = fee, currency = root.TryGetProperty("currency", out var cur) ? cur.ToString() : null, note });
        }
        catch { return null; }
    }

    private static bool TryGetNumber(JsonElement root, out decimal value, params string[] names)
    {
        foreach (var p in root.EnumerateObject())
        {
            if (!names.Contains(p.Name, StringComparer.OrdinalIgnoreCase)) continue;
            if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetDecimal(out value)) return true;
            if (p.Value.ValueKind == JsonValueKind.String && decimal.TryParse(p.Value.GetString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out value)) return true;
        }
        value = 0;
        return false;
    }

    private static void ValidateObject(string json, out JsonDocument doc)
    {
        try { doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json); }
        catch { throw new WorkflowException("Case data must be valid JSON, for example {\"enquiry\": \"...\"}.", 400); }
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            doc.Dispose();
            throw new WorkflowException("Case data must be a JSON object, for example {\"enquiry\": \"...\"}.", 400);
        }
    }

    private static string Truncate(string s, int max) => string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s[..max]);
}
