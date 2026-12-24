using ChoiApp.Server.Models;
using Microsoft.EntityFrameworkCore;

namespace ChoiApp.Server.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<User> Users => Set<User>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<ExternalLogin> ExternalLogins => Set<ExternalLogin>();
    public DbSet<AIAgent> AIAgents => Set<AIAgent>();
    public DbSet<AgentConfiguration> AgentConfigurations => Set<AgentConfiguration>();
    public DbSet<AgentInstruction> AgentInstructions => Set<AgentInstruction>();
    public DbSet<AgentSkill> AgentSkills => Set<AgentSkill>();
    public DbSet<AgentTool> AgentTools => Set<AgentTool>();
    public DbSet<AgentModelConfiguration> AgentModelConfigurations => Set<AgentModelConfiguration>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationMessage> ConversationMessages => Set<ConversationMessage>();
    public DbSet<VoiceSession> VoiceSessions => Set<VoiceSession>();
    public DbSet<VoiceTranscript> VoiceTranscripts => Set<VoiceTranscript>();
    public DbSet<Workflow> Workflows => Set<Workflow>();
    public DbSet<WorkflowStep> WorkflowSteps => Set<WorkflowStep>();
    public DbSet<WorkflowAgentMapping> WorkflowAgentMappings => Set<WorkflowAgentMapping>();
    public DbSet<WorkflowExecution> WorkflowExecutions => Set<WorkflowExecution>();
    public DbSet<TaskItem> Tasks => Set<TaskItem>();
    public DbSet<TaskAssignment> TaskAssignments => Set<TaskAssignment>();
    public DbSet<TaskExecutionLog> TaskExecutionLogs => Set<TaskExecutionLog>();
    public DbSet<TaskResult> TaskResults => Set<TaskResult>();
    public DbSet<KnowledgeBase> KnowledgeBases => Set<KnowledgeBase>();
    public DbSet<KnowledgeDocument> KnowledgeDocuments => Set<KnowledgeDocument>();
    public DbSet<DocumentChunk> DocumentChunks => Set<DocumentChunk>();
    public DbSet<ApprovalRequest> ApprovalRequests => Set<ApprovalRequest>();
    public DbSet<ApprovalDecision> ApprovalDecisions => Set<ApprovalDecision>();
    public DbSet<EvidenceRecord> EvidenceRecords => Set<EvidenceRecord>();
    public DbSet<AgentPerformance> AgentPerformance => Set<AgentPerformance>();
    public DbSet<ModelUsage> ModelUsage => Set<ModelUsage>();
    public DbSet<ModelExecutionLog> ModelExecutionLogs => Set<ModelExecutionLog>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ErrorLog> ErrorLogs => Set<ErrorLog>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<UserAgentProfile> UserAgentProfiles => Set<UserAgentProfile>();
    public DbSet<AgentVoiceSetting> AgentVoiceSettings => Set<AgentVoiceSetting>();
    public DbSet<AgentMemory> AgentMemories => Set<AgentMemory>();
    public DbSet<ModelConfiguration> ModelConfigurations => Set<ModelConfiguration>();
    public DbSet<VoiceProviderConfiguration> VoiceProviderConfigurations => Set<VoiceProviderConfiguration>();
    public DbSet<UserWorkflowAssignment> UserWorkflowAssignments => Set<UserWorkflowAssignment>();
    public DbSet<LocalRuntimeDevice> LocalRuntimeDevices => Set<LocalRuntimeDevice>();
    public DbSet<LocalRuntimeTask> LocalRuntimeTasks => Set<LocalRuntimeTask>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Role>().HasIndex(x => x.RoleCode).IsUnique();
        b.Entity<Permission>().HasIndex(x => x.Code).IsUnique();

        b.Entity<RolePermission>().HasKey(x => new { x.RoleId, x.PermissionId });
        b.Entity<RolePermission>().HasOne(x => x.Role).WithMany(x => x.RolePermissions).HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<RolePermission>().HasOne(x => x.Permission).WithMany(x => x.RolePermissions).HasForeignKey(x => x.PermissionId).OnDelete(DeleteBehavior.Cascade);

        b.Entity<User>().HasIndex(x => x.Username).IsUnique();
        b.Entity<User>().HasIndex(x => x.Email).IsUnique().HasFilter("[Email] IS NOT NULL");
        b.Entity<ExternalLogin>().HasIndex(x => new { x.Provider, x.ProviderKey }).IsUnique();
        b.Entity<ExternalLogin>().HasIndex(x => x.UserId);
        b.Entity<ExternalLogin>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserRole>().HasKey(x => new { x.UserId, x.RoleId });
        b.Entity<UserRole>().HasOne(x => x.User).WithMany(x => x.UserRoles).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserRole>().HasOne(x => x.Role).WithMany(x => x.UserRoles).HasForeignKey(x => x.RoleId).OnDelete(DeleteBehavior.Restrict);

        b.Entity<AIAgent>().HasIndex(x => x.AgentId).IsUnique();
        b.Entity<AgentConfiguration>().HasOne(x => x.Agent).WithMany(x => x.Configurations).HasForeignKey(x => x.AgentRefId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AgentInstruction>().HasOne(x => x.Agent).WithMany(x => x.Instructions).HasForeignKey(x => x.AgentRefId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AgentSkill>().HasOne(x => x.Agent).WithMany(x => x.Skills).HasForeignKey(x => x.AgentRefId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AgentTool>().HasOne(x => x.Agent).WithMany(x => x.AgentTools).HasForeignKey(x => x.AgentRefId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AgentModelConfiguration>().HasOne(x => x.Agent).WithMany(x => x.ModelConfigurations).HasForeignKey(x => x.AgentRefId).OnDelete(DeleteBehavior.Cascade);

        b.Entity<Conversation>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Conversation>().HasOne(x => x.Agent).WithMany().HasForeignKey(x => x.AgentRefId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<ConversationMessage>().HasOne(x => x.Conversation).WithMany(x => x.Messages).HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ConversationMessage>().HasIndex(x => new { x.ConversationId, x.CreatedAt });

        b.Entity<VoiceSession>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<VoiceSession>().HasOne(x => x.Agent).WithMany().HasForeignKey(x => x.AgentRefId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<VoiceTranscript>().HasOne(x => x.VoiceSession).WithMany(x => x.Transcripts).HasForeignKey(x => x.VoiceSessionId).OnDelete(DeleteBehavior.Cascade);

        b.Entity<Workflow>().HasIndex(x => x.WorkflowCode).IsUnique();
        b.Entity<WorkflowStep>().HasOne(x => x.Workflow).WithMany(x => x.Steps).HasForeignKey(x => x.WorkflowId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<WorkflowStep>().HasIndex(x => new { x.WorkflowId, x.StepOrder }).IsUnique();
        b.Entity<WorkflowAgentMapping>().HasOne(x => x.Workflow).WithMany().HasForeignKey(x => x.WorkflowId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<WorkflowAgentMapping>().HasOne(x => x.Step).WithMany(x => x.AgentMappings).HasForeignKey(x => x.WorkflowStepId).OnDelete(DeleteBehavior.Cascade);

        b.Entity<WorkflowExecution>().HasIndex(x => x.CaseNumber).IsUnique();
        b.Entity<WorkflowExecution>().HasOne(x => x.Workflow).WithMany().HasForeignKey(x => x.WorkflowId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<WorkflowExecution>().HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<WorkflowExecution>().HasOne(x => x.StartedBy).WithMany().HasForeignKey(x => x.StartedByUserId).OnDelete(DeleteBehavior.Restrict);

        b.Entity<TaskItem>().HasOne(x => x.Execution).WithMany(x => x.Tasks).HasForeignKey(x => x.ExecutionId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<TaskItem>().HasOne(x => x.Step).WithMany().HasForeignKey(x => x.WorkflowStepId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<TaskItem>().HasIndex(x => new { x.ExecutionId, x.WorkflowStepId }).IsUnique();
        b.Entity<TaskAssignment>().HasOne(x => x.Task).WithMany(x => x.Assignments).HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<TaskAssignment>().HasOne(x => x.AssigneeUser).WithMany().HasForeignKey(x => x.AssigneeUserId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<TaskExecutionLog>().HasOne(x => x.Task).WithMany(x => x.Logs).HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<TaskResult>().HasOne(x => x.Task).WithMany(x => x.Results).HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.Cascade);

        b.Entity<KnowledgeDocument>().HasOne(x => x.KnowledgeBase).WithMany(x => x.Documents).HasForeignKey(x => x.KnowledgeBaseId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DocumentChunk>().HasOne(x => x.Document).WithMany(x => x.Chunks).HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<DocumentChunk>().HasIndex(x => new { x.DocumentId, x.ChunkIndex });

        b.Entity<ApprovalRequest>().HasOne(x => x.Execution).WithMany(x => x.ApprovalRequests).HasForeignKey(x => x.ExecutionId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ApprovalRequest>().HasOne(x => x.Task).WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<ApprovalRequest>().HasOne(x => x.Step).WithMany().HasForeignKey(x => x.WorkflowStepId).OnDelete(DeleteBehavior.Restrict);
        b.Entity<ApprovalRequest>().HasIndex(x => new { x.Status, x.ApproverRole });
        b.Entity<ApprovalDecision>().HasOne(x => x.ApprovalRequest).WithMany(x => x.Decisions).HasForeignKey(x => x.ApprovalRequestId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ApprovalDecision>().HasOne(x => x.DecidedBy).WithMany().HasForeignKey(x => x.DecidedByUserId).OnDelete(DeleteBehavior.Restrict);

        b.Entity<EvidenceRecord>().HasOne(x => x.Execution).WithMany(x => x.Evidence).HasForeignKey(x => x.ExecutionId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<EvidenceRecord>().HasOne(x => x.Task).WithMany().HasForeignKey(x => x.TaskId).OnDelete(DeleteBehavior.NoAction);
        b.Entity<EvidenceRecord>().HasOne(x => x.RecordedBy).WithMany().HasForeignKey(x => x.RecordedByUserId).OnDelete(DeleteBehavior.Restrict);

        b.Entity<AgentPerformance>().HasIndex(x => new { x.AgentId, x.PeriodStart });
        b.Entity<ModelUsage>().HasIndex(x => new { x.AgentId, x.CreatedAt });
        b.Entity<ModelExecutionLog>().HasIndex(x => x.CreatedAt);
        b.Entity<AuditLog>().HasIndex(x => x.CreatedAt);
        b.Entity<ErrorLog>().HasIndex(x => x.CreatedAt);
        b.Entity<Customer>().HasIndex(x => x.Name);

        b.Entity<UserAgentProfile>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserAgentProfile>().HasOne(x => x.Agent).WithMany().HasForeignKey(x => x.AgentRefId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserAgentProfile>().HasIndex(x => new { x.UserId, x.AgentRefId }).IsUnique();

        b.Entity<AgentVoiceSetting>().HasOne(x => x.Agent).WithMany().HasForeignKey(x => x.AgentRefId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AgentVoiceSetting>().HasIndex(x => new { x.AgentRefId, x.UserId }).IsUnique();

        b.Entity<AgentMemory>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AgentMemory>().HasOne(x => x.Agent).WithMany().HasForeignKey(x => x.AgentRefId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<AgentMemory>().HasIndex(x => new { x.UserId, x.AgentRefId, x.MemoryKey }).IsUnique();

        b.Entity<UserWorkflowAssignment>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserWorkflowAssignment>().HasOne(x => x.Workflow).WithMany().HasForeignKey(x => x.WorkflowId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserWorkflowAssignment>().HasIndex(x => new { x.UserId, x.WorkflowId }).IsUnique();

        b.Entity<LocalRuntimeDevice>().HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<LocalRuntimeDevice>().HasIndex(x => x.TokenHash).IsUnique();
        b.Entity<LocalRuntimeTask>().HasIndex(x => new { x.UserId, x.Status, x.CreatedAt });
    }
}
