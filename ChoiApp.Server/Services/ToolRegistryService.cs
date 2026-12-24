using ChoiApp.Server.Data;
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
        new() { Name = "search_customers", Description = "Search permitted customer records.", RequiresApproval = false, RequiredPermission = "customers.read" },
        new() { Name = "create_customer", Description = "Create a new customer record.", RequiresApproval = true, RequiredPermission = "customers.write" },
        new() { Name = "search_knowledge", Description = "Search approved knowledge documents.", RequiresApproval = false, RequiredPermission = "knowledge.read" },
        new() { Name = "trigger_workflow", Description = "Trigger an assigned business workflow.", RequiresApproval = true, RequiredPermission = "workflows.execute" },
        new() { Name = "prepare_report", Description = "Prepare a business summary report.", RequiresApproval = false, RequiredPermission = "reports.read" }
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
}
