using System.Text;
using System.Text.Json;
using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Services;

public class AssistantService
{
    private readonly AppDbContext _db;
    private readonly QwenClient _qwen;
    private readonly AuditService _audit;
    private readonly ToolRegistryService _tools;

    public AssistantService(AppDbContext db, QwenClient qwen, AuditService audit, ToolRegistryService tools)
    {
        _db = db; _qwen = qwen; _audit = audit; _tools = tools;
    }

    public async Task<(Conversation Conversation, ConversationMessage UserMessage, ConversationMessage AssistantMessage, QwenResult Result)> ChatAsync(
        Guid userId, string? username, IEnumerable<string> roles, IEnumerable<string> perms, string message, string? agentCode, Guid? conversationId, string channel, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(message)) throw new WorkflowException("Write a question first.", 400);
        if (message.Length > 8000) throw new WorkflowException("The message is too long.", 400);

        var permSet = perms.ToHashSet();
        AIAgent? agent = null;
        if (!string.IsNullOrWhiteSpace(agentCode))
            agent = await _db.AIAgents.FirstOrDefaultAsync(a => a.AgentId == agentCode, ct);
        if (!string.IsNullOrWhiteSpace(agentCode) && agent == null) throw new WorkflowException($"Agent {agentCode} was not found.", 404);
        if (agent != null && !agent.IsActive) throw new WorkflowException($"Agent {agent.AgentId} is not active.", 400);

        var conversation = conversationId.HasValue
            ? await _db.Conversations.Include(c => c.Messages).FirstOrDefaultAsync(c => c.Id == conversationId.Value, ct)
            : null;
        if (conversationId.HasValue && (conversation == null || conversation.UserId != userId))
            throw new WorkflowException("Conversation was not found.", 404);
        if (conversation == null)
        {
            conversation = new Conversation
            {
                UserId = userId, AgentRefId = agent?.Id,
                Title = message.Length > 60 ? message[..60] : message,
                Channel = channel, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
            };
            _db.Conversations.Add(conversation);
            await _db.SaveChangesAsync(ct);
            conversation.Messages = new List<ConversationMessage>();
        }

        var userMsg = new ConversationMessage { ConversationId = conversation.Id, Role = "user", Content = message, AgentId = agent?.AgentId, CreatedAt = DateTime.UtcNow };
        _db.ConversationMessages.Add(userMsg);
        await _db.SaveChangesAsync(ct);

        var context = await BuildContextAsync(roles, permSet, ct);
        context += await _tools.ExecuteAuthorizedContextToolsAsync(userId, message, ct);
        var systemPrompt = agent?.SystemInstructions ?? "You are the Choi AI Business Operations assistant.";
        systemPrompt += "\n\nYou answer questions about this business using only the live system context supplied below. " +
                        "If the data does not contain the answer, say what is missing. Never invent numbers, approvals or customers. " +
                        "You cannot approve gates, send messages or change data. Direct the user to the correct page or role." +
                        "\n\nKeep the reply short: at most 3 short sentences (60 words or fewer). Give the direct answer first. " +
                        "Do not show reasoning or thinking steps.\n\n" +
                        "Live system context (already filtered for this user's permissions):\n" + context;

        var messages = new List<QwenMessage> { new() { Role = "system", Content = systemPrompt } };
        foreach (var m in conversation.Messages.Where(m => m.Id != userMsg.Id).OrderBy(m => m.CreatedAt).TakeLast(10))
            messages.Add(new QwenMessage { Role = m.Role == "assistant" ? "assistant" : "user", Content = m.Content });
        messages.Add(new QwenMessage { Role = "user", Content = message });

        var modelCfg = agent == null ? null : await _db.AgentModelConfigurations
            .FirstOrDefaultAsync(m => m.AgentRefId == agent.Id && m.IsActive, ct);
        // The chatbox always uses the fast path: think=true on the local CPU model spends 10+ minutes on reasoning.
        // The Qwen client adds the /no_think soft switch when Think is false.
        var result = await _qwen.ChatAsync(new QwenRequest
        {
            AgentId = agent?.AgentId, UserId = userId, Messages = messages,
            Think = false,
            Temperature = modelCfg?.Temperature ?? 0.3,
            TopP = modelCfg?.TopP ?? 0.9,
            MaxTokens = Math.Min(modelCfg?.MaxTokens ?? 1024, 1024),
            ThinkingBudget = 0,
            ReasoningReserve = 1024,
            ContextWindow = 8192,
            TimeoutSeconds = 1500
        }, ct);

        var assistantMsg = new ConversationMessage
        {
            ConversationId = conversation.Id, Role = "assistant", Content = result.Content,
            AgentId = agent?.AgentId, TokensUsed = result.PromptTokens + result.CompletionTokens, CreatedAt = DateTime.UtcNow
        };
        _db.ConversationMessages.Add(assistantMsg);
        conversation.UpdatedAt = DateTime.UtcNow;
        if (agent != null) conversation.AgentRefId ??= agent.Id;
        await _db.SaveChangesAsync(ct);
        await _audit.WriteAsync(userId, "assistant.chat", "Conversation", conversation.Id.ToString(), new { agent = agent?.AgentId, channel });

        return (conversation, userMsg, assistantMsg, result);
    }

    private async Task<string> BuildContextAsync(IEnumerable<string> roles, HashSet<string> perms, CancellationToken ct)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"User roles: {string.Join(", ", roles)}");
        sb.AppendLine($"UTC now: {DateTime.UtcNow:yyyy-MM-dd HH:mm}");

        if (perms.Contains("workflows.view"))
        {
            var wfs = await _db.Workflows.OrderBy(w => w.WorkflowCode).Select(w => new { w.WorkflowCode, w.Name, Steps = w.Steps.Count }).ToListAsync(ct);
            sb.AppendLine("\nWorkflows:");
            foreach (var w in wfs) sb.AppendLine($"- {w.WorkflowCode} {w.Name} ({w.Steps} steps)");

            var cases = await _db.WorkflowExecutions.OrderByDescending(e => e.UpdatedAt).Take(15)
                .Select(e => new { e.CaseNumber, Workflow = e.Workflow!.WorkflowCode, e.Status, e.CurrentStepOrder, Steps = e.Workflow!.Steps.Count, e.UpdatedAt }).ToListAsync(ct);
            sb.AppendLine("\nRecent cases:");
            if (cases.Count == 0) sb.AppendLine("- none");
            foreach (var c in cases) sb.AppendLine($"- {c.CaseNumber} {c.Workflow} {c.Status} step {c.CurrentStepOrder}/{c.Steps} updated {c.UpdatedAt:yyyy-MM-dd HH:mm}");
        }

        if (perms.Contains("agents.view"))
        {
            var agents = await _db.AIAgents.OrderBy(a => a.AgentId).Select(a => new { a.AgentId, a.Name, a.RoleTitle, a.IsActive, a.ThinkingEnabled }).ToListAsync(ct);
            sb.AppendLine("\nAgents:");
            foreach (var a in agents) sb.AppendLine($"- {a.AgentId} {a.Name}: {a.RoleTitle} ({(a.IsActive ? "active" : "inactive")}, thinking {(a.ThinkingEnabled ? "on" : "off")})");
        }

        if (perms.Contains("customers.view"))
        {
            var customers = await _db.Customers.OrderByDescending(c => c.UpdatedAt).Take(20)
                .Select(c => new { c.Name, c.Email, c.City, c.Country, c.Status }).ToListAsync(ct);
            sb.AppendLine("\nCustomers:");
            if (customers.Count == 0) sb.AppendLine("- none");
            foreach (var c in customers) sb.AppendLine($"- {c.Name} ({c.Status}) {c.City} {c.Country} {c.Email}");
        }

        if (perms.Contains("operations.view"))
        {
            var approvals = await _db.ApprovalRequests.Where(a => a.Status == "Pending")
                .Select(a => new { a.Title, a.ApproverRole, a.Execution!.CaseNumber }).ToListAsync(ct);
            sb.AppendLine("\nPending approvals:");
            if (approvals.Count == 0) sb.AppendLine("- none");
            foreach (var a in approvals) sb.AppendLine($"- {a.Title} needs {a.ApproverRole}");

            var tasks = await _db.Tasks.Where(t => t.Status == "Pending" || t.Status == "InProgress" || t.Status == "WaitingManual")
                .OrderByDescending(t => t.CreatedAt).Take(15)
                .Select(t => new { t.Title, t.Kind, t.Status, t.AgentId }).ToListAsync(ct);
            sb.AppendLine("\nOpen tasks:");
            if (tasks.Count == 0) sb.AppendLine("- none");
            foreach (var t in tasks) sb.AppendLine($"- {t.Title} [{t.Kind}] {t.Status} {(t.AgentId ?? "")}");
        }

        if (perms.Contains("reports.view"))
        {
            var completed = await _db.WorkflowExecutions.CountAsync(e => e.Status == "Completed", ct);
            var open = await _db.WorkflowExecutions.CountAsync(e => e.Status == "InProgress" || e.Status == "WaitingApproval" || e.Status == "WaitingManual", ct);
            var pending = await _db.ApprovalRequests.CountAsync(a => a.Status == "Pending", ct);
            var tokens = await _db.ModelUsage.SumAsync(m => (long?)m.TotalTokens, ct) ?? 0;
            sb.AppendLine($"\nReport numbers: completed cases {completed}, open cases {open}, pending approvals {pending}, model tokens used {tokens}.");
        }

        var kb = await _db.KnowledgeDocuments.OrderByDescending(d => d.CreatedAt).Take(5)
            .Select(d => new { d.Title, d.Content }).ToListAsync(ct);
        if (kb.Count > 0)
        {
            sb.AppendLine("\nKnowledge documents (excerpts):");
            foreach (var d in kb) sb.AppendLine($"- {d.Title}: {(d.Content.Length > 600 ? d.Content[..600] : d.Content)}");
        }
        return sb.ToString();
    }
}
