using System.Text.Json;
using ChoiApp.Server.Models;
using ChoiApp.Server.Services;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Data;

public class BootstrapOptions
{
    public string OwnerUsername { get; set; } = "owner";
    public string OwnerPassword { get; set; } = "";
    public string OwnerDisplayName { get; set; } = "Local owner";
    public string? OwnerEmail { get; set; }
    public string ClientUsername { get; set; } = "client";
    public string? ClientPassword { get; set; }
    public string ClientDisplayName { get; set; } = "Client contact";
    public bool AllowDevDefault { get; set; }
}

public static class DbSeeder
{
    public const string DevOwnerPassword = "ChoiLocal2026!";
    public const string DevClientPassword = "ChoiClient2026!";

    private static readonly (string Code, string Name, string Desc)[] PermissionDefs =
    {
        ("dashboard.view", "View dashboard", "See dashboard numbers and activity"),
        ("workflows.view", "View workflows", "See workflow definitions and cases"),
        ("workflows.run", "Run workflows", "Start cases, complete manual steps and assign tasks"),
        ("approvals.decide", "Decide approvals", "Approve or reject approval gates for own role"),
        ("agents.view", "View agents", "See AI agent definitions"),
        ("agents.manage", "Manage agents", "Change agent settings and status"),
        ("customers.view", "View customers", "See customer records"),
        ("customers.manage", "Manage customers", "Create, change and archive customers"),
        ("operations.view", "View operations", "See cases, approvals and activity"),
        ("operations.manage", "Manage operations", "Assign tasks and manage cases"),
        ("reports.view", "View reports", "See reports and analytics"),
        ("settings.view", "View settings", "See account and system settings"),
        ("settings.manage", "Manage settings", "Change system settings and users"),
        ("assistant.use", "Use assistant", "Ask the AI assistant"),
        ("voice.use", "Use voice", "Use speech input and spoken replies"),
        ("voice.input", "Use voice input", "Use microphone speech-to-text input"),
        ("voice.output", "Use voice output", "Use spoken text-to-speech replies"),
        ("knowledge.manage", "Manage knowledge", "Upload and remove knowledge documents"),
        ("audit.view", "View audit log", "Read audit and error logs")
    };

    private static readonly Dictionary<string, string[]> RolePermissions = new()
    {
        ["CEO"] = PermissionDefs.Select(p => p.Code).ToArray(),
        ["CLIENT"] = new[] { "dashboard.view", "workflows.view", "workflows.run", "agents.view", "customers.view", "customers.manage", "operations.view", "reports.view", "settings.view", "approvals.decide", "assistant.use", "voice.use", "voice.input", "voice.output" }
    };

    public static string[] PermissionsFor(string roleCode) =>
        RolePermissions.TryGetValue(roleCode, out var p) ? p : new[] { "dashboard.view", "workflows.view", "assistant.use" };

    public static async Task SeedAsync(AppDbContext db, BootstrapOptions boot, IConfiguration cfg, ILogger log)
    {
        var now = DateTime.UtcNow;

        // Permissions
        var existingPerms = await db.Permissions.ToDictionaryAsync(p => p.Code);
        foreach (var (code, name, desc) in PermissionDefs)
            if (!existingPerms.ContainsKey(code))
                db.Permissions.Add(new Permission { Code = code, Name = name, Description = desc });
        await db.SaveChangesAsync();

        // Roles
        var agentsJsonPath = Path.Combine(AppContext.BaseDirectory, "Seed", "agents.json");
        var agentsData = JsonSerializer.Deserialize<List<AgentSeed>>(await File.ReadAllTextAsync(agentsJsonPath), JsonOpts) ?? new();
        var workflowsPath = Path.Combine(AppContext.BaseDirectory, "Seed", "workflows.json");
        var workflowsData = JsonSerializer.Deserialize<List<WorkflowSeed>>(await File.ReadAllTextAsync(workflowsPath), JsonOpts) ?? new();

        var roleDefs = new List<(string Code, string Title, string Type, string? ReportsTo, string? Desc)>
        {
            ("CEO", "Chief Executive Officer", "human", null, "Owns approvals, priorities and the business relationship."),
            ("CLIENT", "Client", "human", null, "External client contact. Decides client approval gates.")
        };
        foreach (var a in agentsData)
            roleDefs.Add((a.AgentId, $"{a.Name} (AI agent role)", "agent", "CEO", a.RoleTitle));

        var roles = await db.Roles.ToDictionaryAsync(r => r.RoleCode);
        foreach (var r in roleDefs)
            if (!roles.ContainsKey(r.Code))
            {
                var role = new Role { RoleCode = r.Code, Title = r.Title, RoleType = r.Type, ReportsTo = r.ReportsTo, Description = r.Desc, CreatedAt = now };
                db.Roles.Add(role);
                roles[r.Code] = role;
            }
        await db.SaveChangesAsync();

        var perms = await db.Permissions.ToDictionaryAsync(p => p.Code);
        var existingRp = await db.RolePermissions.Select(x => new { x.RoleId, x.PermissionId }).ToListAsync();
        foreach (var role in roles.Values)
        {
            foreach (var code in PermissionsFor(role.RoleCode))
            {
                if (perms.TryGetValue(code, out var perm) && !existingRp.Any(x => x.RoleId == role.Id && x.PermissionId == perm.Id))
                {
                    db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = perm.Id });
                    existingRp.Add(new { RoleId = role.Id, PermissionId = perm.Id });
                }
            }
        }
        await db.SaveChangesAsync();

        // Users (skip bootstrap owner in cloud if password is not configured, so agents/workflows still seed)
        var users = await db.Users.ToDictionaryAsync(u => u.Username);
        var ownerPwd = boot.OwnerPassword;
        if (string.IsNullOrWhiteSpace(ownerPwd) && !boot.AllowDevDefault)
        {
            log.LogWarning("CHOI_BOOTSTRAP_PASSWORD is not set and Bootstrap:AllowDevDefault is false; skipping bootstrap owner user creation.");
        }
        else
        {
            if (string.IsNullOrWhiteSpace(ownerPwd)) ownerPwd = DevOwnerPassword;
            if (!users.ContainsKey(boot.OwnerUsername))
                await CreateUser(db, boot.OwnerUsername, boot.OwnerDisplayName, boot.OwnerEmail, ownerPwd, new[] { "CEO" }, "CEO", log);
            else if (boot.AllowDevDefault && !PasswordHasher.Verify(ownerPwd, users[boot.OwnerUsername].PasswordHash, users[boot.OwnerUsername].PasswordSalt) && boot.OwnerPassword == "")
                log.LogInformation("Owner user exists; existing password kept.");
        }

        if (boot.AllowDevDefault)
        {
            var clientPwd = string.IsNullOrWhiteSpace(boot.ClientPassword) ? DevClientPassword : boot.ClientPassword;
            if (!users.ContainsKey(boot.ClientUsername))
                await CreateUser(db, boot.ClientUsername, boot.ClientDisplayName, null, clientPwd, new[] { "CLIENT" }, "CEO", log);
        }
        else if (!string.IsNullOrWhiteSpace(boot.ClientPassword) && !users.ContainsKey(boot.ClientUsername))
        {
            await CreateUser(db, boot.ClientUsername, boot.ClientDisplayName, null, boot.ClientPassword, new[] { "CLIENT" }, "CEO", log);
        }

        // Agents
        var existingAgents = await db.AIAgents.Include(a => a.Configurations).ToDictionaryAsync(a => a.AgentId);
        foreach (var a in agentsData)
        {
            if (existingAgents.ContainsKey(a.AgentId)) continue;
            var thinking = new[] { "AG-00", "AG-02", "AG-04", "AG-07", "AG-10", "AG-12" }.Contains(a.AgentId);
            var agent = new AIAgent
            {
                AgentId = a.AgentId,
                Name = a.Name,
                RoleTitle = a.RoleTitle,
                JobDescription = a.JobDescription,
                SystemInstructions = BuildInstructions(a, cfg),
                Responsibilities = BuildResponsibilities(a),
                KnowledgeBaseAccess = "Organisation knowledge base (read)",
                Tools = a.ToolAccess.Length > 0 ? string.Join(", ", a.ToolAccess) : "none (advisory only)",
                Permissions = "read_only; no external actions; no approval authority",
                IsActive = true,
                ThinkingEnabled = thinking,
                VoiceEnabled = true,
                VoiceId = "alloy",
                VoiceLanguage = "en",
                CreatedAt = now,
                UpdatedAt = now
            };
            agent.Configurations.Add(new AgentConfiguration { Temperature = 0.3, TopP = 0.9, MaxTokens = 1024, ContextWindow = 8192, ThinkingEnabled = thinking, ThinkingBudget = thinking ? 2048 : 0, ResponseStyle = "structured", UpdatedAt = now });
            agent.Instructions.Add(new AgentInstruction { Title = "Core system instructions", Content = agent.SystemInstructions, Priority = 1, IsActive = true, CreatedAt = now });
            agent.ModelConfigurations.Add(new AgentModelConfiguration
            {
                Provider = "ollama",
                ModelName = cfg["Ai:Qwen:Model"] ?? "qwen3:4b",
                BaseUrl = cfg["Ai:Qwen:BaseUrl"],
                Temperature = 0.3, TopP = 0.9, MaxTokens = 1024,
                ThinkingEnabled = thinking, ThinkingBudget = thinking ? 2048 : 0,
                IsActive = true, UpdatedAt = now
            });
            foreach (var skill in new[] { "workflow analysis", "structured drafting", "evidence separation" })
                agent.Skills.Add(new AgentSkill { Name = skill, Level = "standard" });
            db.AIAgents.Add(agent);
        }
        await db.SaveChangesAsync();

        // Workflows
        var existingWf = await db.Workflows.Include(w => w.Steps).ToDictionaryAsync(w => w.WorkflowCode);
        foreach (var w in workflowsData)
        {
            if (existingWf.ContainsKey(w.Code)) continue;
            var wf = new Workflow
            {
                WorkflowCode = w.Code, Name = w.Name, Description = w.Description,
                OwnerRole = w.OwnerRole, IsActive = true, CreatedAt = now
            };
            foreach (var s in w.Steps)
            {
                var step = new WorkflowStep
                {
                    StepOrder = s.Order, StepKey = s.Key, Name = s.Name, Kind = s.Kind,
                    AgentId = s.AgentId, ApproverRole = s.ApproverRole,
                    TaskDescription = s.Task, InputContractJson = s.InputContractJson,
                    OutputKey = s.OutputKey, IsActive = true
                };
                wf.Steps.Add(step);
            }
            db.Workflows.Add(wf);
        }
        await db.SaveChangesAsync();

        // Agent mappings after workflow and step ids exist.
        var mapped = false;
        foreach (var w in workflowsData)
        {
            var wf = await _dbWorkflow(db, w.Code);
            if (wf == null) continue;
            foreach (var step in wf.Steps)
            {
                if (string.IsNullOrWhiteSpace(step.AgentId)) continue;
                if (await db.WorkflowAgentMappings.AnyAsync(m => m.WorkflowStepId == step.Id)) continue;
                db.WorkflowAgentMappings.Add(new WorkflowAgentMapping { WorkflowId = wf.Id, WorkflowStepId = step.Id, AgentId = step.AgentId!, MappingRole = "executor" });
                mapped = true;
            }
        }
        if (mapped) await db.SaveChangesAsync();

        // Refresh agent performance rows lazily; nothing else to seed.
        log.LogInformation("Seed complete: {Roles} roles, {Agents} agents, {Workflows} workflows", roles.Count, existingAgents.Count, existingWf.Count);
    }

    private static Task<Workflow?> _dbWorkflow(AppDbContext db, string code) =>
        db.Workflows.Include(w => w.Steps).FirstOrDefaultAsync(w => w.WorkflowCode == code);

    private static async Task CreateUser(AppDbContext db, string username, string displayName, string? email, string password, string[] roleCodes, string seedBy, ILogger log)
    {
        var (hash, salt) = PasswordHasher.Hash(password);
        var user = new User
        {
            Username = username, DisplayName = displayName, Email = email,
            PasswordHash = hash, PasswordSalt = salt, IsActive = true,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        var roles = await db.Roles.Where(r => roleCodes.Contains(r.RoleCode)).ToListAsync();
        foreach (var r in roles)
            db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = r.Id, AssignedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        log.LogInformation("Created user {Username} with roles {Roles}", username, string.Join(",", roleCodes));
    }

    private static string BuildInstructions(AgentSeed a, IConfiguration cfg)
    {
        var wf = a.WorkflowIds.Length > 0 ? string.Join(", ", a.WorkflowIds) : "none";
        return $"You are {a.AgentId} {a.Name}, the {a.RoleTitle} agent in the Choi AI Business Operations Platform.\n\n" +
               $"Role summary:\n{a.JobDescription}\n\n" +
               "Mandatory rules:\n" +
               "1. Use only the facts supplied in the case data and prior step outputs. Do not invent facts, numbers, laws, prices or approvals.\n" +
               "2. You are advisory only. You cannot approve any contract, payment, appointment or fee. A named human role must approve every gate.\n" +
               "3. Do not claim to have contacted anyone, sent anything, or verified anything externally.\n" +
               "4. If required information is missing, state the gap clearly and list what the human must supply.\n" +
               "5. Label your output clearly and separate Facts, Gaps, Risks and Recommended next step.\n" +
               "6. Keep the reply concise and structured. Never output hidden reasoning.\n" +
               $"Workflows you support: {wf}.";
    }

    private static string BuildResponsibilities(AgentSeed a)
    {
        var lines = a.JobDescription.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var key = lines.FirstOrDefault(l => l.StartsWith("Key tasks", StringComparison.OrdinalIgnoreCase)) ?? lines.FirstOrDefault() ?? a.RoleTitle;
        return key.Length > 1500 ? key[..1500] : key;
    }

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private class AgentSeed
    {
        public string AgentId { get; set; } = "";
        public string Name { get; set; } = "";
        public string RoleTitle { get; set; } = "";
        public string JobDescription { get; set; } = "";
        public string[] WorkflowIds { get; set; } = Array.Empty<string>();
        public string[] ToolAccess { get; set; } = Array.Empty<string>();
    }

    private class WorkflowSeed
    {
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public string Description { get; set; } = "";
        public string OwnerRole { get; set; } = "CEO";
        public List<StepSeed> Steps { get; set; } = new();
    }

    private class StepSeed
    {
        public int Order { get; set; }
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        public string Kind { get; set; } = "agent";
        public string? AgentId { get; set; }
        public string? ApproverRole { get; set; }
        public string? Task { get; set; }
        public string? InputContractJson { get; set; }
        public string? OutputKey { get; set; }
    }
}
