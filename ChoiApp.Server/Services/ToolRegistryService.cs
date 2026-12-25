using ChoiApp.Server.Data;
using ChoiApp.Server.Models;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Services;

public class ToolDefinition
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public bool RequiresApproval { get; set; }
    public string RequiredPermission { get; set; } = "";
}

public class ToolRegistryService
{
    private readonly AppDbContext _db;
    private readonly AuditService _audit;

    private static readonly IReadOnlyList<ToolDefinition> BuiltInTools = new List<ToolDefinition>
    {
        new() { Name = "search_customers", Description = "Search permitted customer records.", RequiresApproval = false, RequiredPermission = "customers.view" },
        new() { Name = "create_customer", Description = "Create a new customer record.", RequiresApproval = true, RequiredPermission = "customers.manage" },
        new() { Name = "search_knowledge", Description = "Search approved knowledge documents.", RequiresApproval = false, RequiredPermission = "dashboard.view" },
        new() { Name = "trigger_workflow", Description = "Trigger an assigned business workflow.", RequiresApproval = true, RequiredPermission = "workflows.run" },
        new() { Name = "prepare_report", Description = "Prepare a business summary report.", RequiresApproval = false, RequiredPermission = "reports.view" }
    };

    public ToolRegistryService(AppDbContext db, AuditService audit)
    {
        _db = db; _audit = audit;
    }

    public IReadOnlyList<ToolDefinition> GetAvailableTools() => BuiltInTools;

    public async Task<bool> IsToolPermittedAsync(Guid userId, string toolName, CancellationToken ct = default)
    {
        var tool = BuiltInTools.FirstOrDefault(t => t.Name.Equals(toolName, StringComparison.OrdinalIgnoreCase));
        if (tool == null) return false;

        var hasPerm = await _db.UserRoles
            .Where(ur => ur.UserId == userId)
            .SelectMany(ur => ur.Role!.RolePermissions)
            .AnyAsync(rp => rp.Permission!.Code == tool.RequiredPermission || rp.Permission!.Code == "*", ct);

        await _audit.WriteAsync(userId, "ToolPermissionCheck", "Tool", toolName, new { permitted = hasPerm });
        return hasPerm;
    }

    public async Task<string> ExecuteAuthorizedContextToolsAsync(Guid userId, string userMessage, CancellationToken ct = default)
    {
        var lower = userMessage.ToLowerInvariant();
        var results = new List<string>();

        if ((lower.Contains("customer") || lower.Contains("lead") || lower.Contains("client"))
            && await IsToolPermittedAsync(userId, "search_customers", ct))
        {
            var customers = await _db.Customers.AsNoTracking()
                .OrderByDescending(c => c.UpdatedAt)
                .Take(10)
                .Select(c => $"{c.Name} ({c.Status}, {c.City ?? "-"}, {c.Email ?? "-"})")
                .ToListAsync(ct);
            results.Add("Tool[search_customers]: " + (customers.Count > 0 ? string.Join("; ", customers) : "No customers yet."));
        }

        if ((lower.Contains("report") || lower.Contains("summary") || lower.Contains("kpi") || lower.Contains("status"))
            && await IsToolPermittedAsync(userId, "prepare_report", ct))
        {
            var openCases = await _db.WorkflowExecutions.CountAsync(e => e.Status != "Completed" && e.Status != "Cancelled", ct);
            var completedCases = await _db.WorkflowExecutions.CountAsync(e => e.Status == "Completed", ct);
            var pendingApprovals = await _db.ApprovalRequests.CountAsync(a => a.Status == "Pending", ct);
            results.Add($"Tool[prepare_report]: OpenCases={openCases}, CompletedCases={completedCases}, PendingApprovals={pendingApprovals}");
        }

        if ((lower.Contains("doc") || lower.Contains("knowledge") || lower.Contains("policy"))
            && await IsToolPermittedAsync(userId, "search_knowledge", ct))
        {
            var docs = await _db.KnowledgeDocuments.AsNoTracking()
                .OrderByDescending(d => d.CreatedAt)
                .Take(5)
                .Select(d => d.Title)
                .ToListAsync(ct);
            results.Add("Tool[search_knowledge]: " + (docs.Count > 0 ? string.Join(", ", docs) : "No knowledge documents uploaded."));
        }

        return results.Count > 0 ? "\n\nAuthorized Tool Results:\n" + string.Join("\n", results) : "";
    }
}
