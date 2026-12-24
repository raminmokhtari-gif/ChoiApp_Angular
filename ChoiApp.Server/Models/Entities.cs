using System.ComponentModel.DataAnnotations;

namespace ChoiApp.Server.Models;

public class Role
{
    public int Id { get; set; }
    [MaxLength(40)] public string RoleCode { get; set; } = "";
    [MaxLength(120)] public string Title { get; set; } = "";
    [MaxLength(40)] public string RoleType { get; set; } = "";
    [MaxLength(40)] public string? ReportsTo { get; set; }
    [MaxLength(500)] public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
    public ICollection<RolePermission> RolePermissions { get; set; } = new List<RolePermission>();
}

public class Permission
{
    public int Id { get; set; }
    [MaxLength(80)] public string Code { get; set; } = "";
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(300)] public string? Description { get; set; }
    public ICollection<RolePermission> RolePermissions { get; set; } = new List<RolePermission>();
}

public class RolePermission
{
    public int RoleId { get; set; }
    public Role? Role { get; set; }
    public int PermissionId { get; set; }
    public Permission? Permission { get; set; }
}

public class User
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(80)] public string Username { get; set; } = "";
    [MaxLength(120)] public string DisplayName { get; set; } = "";
    [MaxLength(160)] public string? Email { get; set; }
    [MaxLength(160)] public string? CompanyName { get; set; }
    [MaxLength(200)] public string PasswordHash { get; set; } = "";
    [MaxLength(100)] public string PasswordSalt { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
}

public class ExternalLogin
{
    public int Id { get; set; }
    [MaxLength(20)] public string Provider { get; set; } = "";
    [MaxLength(200)] public string ProviderKey { get; set; } = "";
    public Guid UserId { get; set; }
    public User? User { get; set; }
    [MaxLength(160)] public string? Email { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class UserRole
{
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public int RoleId { get; set; }
    public Role? Role { get; set; }
    public DateTime AssignedAt { get; set; }
}

public class AIAgent
{
    public int Id { get; set; }
    [MaxLength(20)] public string AgentId { get; set; } = "";
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(160)] public string RoleTitle { get; set; } = "";
    public string JobDescription { get; set; } = "";
    public string SystemInstructions { get; set; } = "";
    public string Responsibilities { get; set; } = "";
    public string KnowledgeBaseAccess { get; set; } = "";
    public string Tools { get; set; } = "";
    public string Permissions { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public bool ThinkingEnabled { get; set; }
    public bool VoiceEnabled { get; set; } = true;
    [MaxLength(80)] public string VoiceId { get; set; } = "alloy";
    [MaxLength(20)] public string VoiceLanguage { get; set; } = "en";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public ICollection<AgentConfiguration> Configurations { get; set; } = new List<AgentConfiguration>();
    public ICollection<AgentInstruction> Instructions { get; set; } = new List<AgentInstruction>();
    public ICollection<AgentSkill> Skills { get; set; } = new List<AgentSkill>();
    public ICollection<AgentTool> AgentTools { get; set; } = new List<AgentTool>();
    public ICollection<AgentModelConfiguration> ModelConfigurations { get; set; } = new List<AgentModelConfiguration>();
}

public class AgentConfiguration
{
    public int Id { get; set; }
    public int AgentRefId { get; set; }
    public AIAgent? Agent { get; set; }
    public double Temperature { get; set; } = 0.3;
    public double TopP { get; set; } = 0.9;
    public int MaxTokens { get; set; } = 1024;
    public int ContextWindow { get; set; } = 8192;
    public bool ThinkingEnabled { get; set; }
    public int ThinkingBudget { get; set; } = 0;
    [MaxLength(60)] public string ResponseStyle { get; set; } = "structured";
    public DateTime UpdatedAt { get; set; }
}

public class AgentInstruction
{
    public int Id { get; set; }
    public int AgentRefId { get; set; }
    public AIAgent? Agent { get; set; }
    [MaxLength(160)] public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public int Priority { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

public class AgentSkill
{
    public int Id { get; set; }
    public int AgentRefId { get; set; }
    public AIAgent? Agent { get; set; }
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(500)] public string? Description { get; set; }
    [MaxLength(30)] public string Level { get; set; } = "standard";
}

public class AgentTool
{
    public int Id { get; set; }
    public int AgentRefId { get; set; }
    public AIAgent? Agent { get; set; }
    [MaxLength(80)] public string ToolName { get; set; } = "";
    [MaxLength(300)] public string? Description { get; set; }
    [MaxLength(30)] public string PermissionLevel { get; set; } = "read";
    public bool IsEnabled { get; set; } = true;
}

public class AgentModelConfiguration
{
    public int Id { get; set; }
    public int AgentRefId { get; set; }
    public AIAgent? Agent { get; set; }
    [MaxLength(40)] public string Provider { get; set; } = "ollama";
    [MaxLength(80)] public string ModelName { get; set; } = "qwen3:4b";
    [MaxLength(300)] public string? BaseUrl { get; set; }
    public double Temperature { get; set; } = 0.3;
    public double TopP { get; set; } = 0.9;
    public int MaxTokens { get; set; } = 1024;
    public bool ThinkingEnabled { get; set; }
    public int ThinkingBudget { get; set; } = 0;
    public bool IsActive { get; set; } = true;
    public DateTime UpdatedAt { get; set; }
}

public class Conversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public int? AgentRefId { get; set; }
    public AIAgent? Agent { get; set; }
    [MaxLength(200)] public string Title { get; set; } = "New conversation";
    [MaxLength(20)] public string Channel { get; set; } = "text";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public ICollection<ConversationMessage> Messages { get; set; } = new List<ConversationMessage>();
}

public class ConversationMessage
{
    public long Id { get; set; }
    public Guid ConversationId { get; set; }
    public Conversation? Conversation { get; set; }
    [MaxLength(20)] public string Role { get; set; } = "user";
    public string Content { get; set; } = "";
    [MaxLength(20)] public string? AgentId { get; set; }
    public int? TokensUsed { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class VoiceSession
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public int? AgentRefId { get; set; }
    public AIAgent? Agent { get; set; }
    public Guid? ConversationId { get; set; }
    [MaxLength(30)] public string Status { get; set; } = "Active";
    [MaxLength(60)] public string SttProvider { get; set; } = "";
    [MaxLength(60)] public string TtsProvider { get; set; } = "";
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public ICollection<VoiceTranscript> Transcripts { get; set; } = new List<VoiceTranscript>();
}

public class VoiceTranscript
{
    public long Id { get; set; }
    public Guid VoiceSessionId { get; set; }
    public VoiceSession? VoiceSession { get; set; }
    [MaxLength(20)] public string Speaker { get; set; } = "user";
    public string Text { get; set; } = "";
    public double? Confidence { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Workflow
{
    public int Id { get; set; }
    [MaxLength(20)] public string WorkflowCode { get; set; } = "";
    [MaxLength(160)] public string Name { get; set; } = "";
    [MaxLength(500)] public string Description { get; set; } = "";
    [MaxLength(40)] public string OwnerRole { get; set; } = "CEO";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public ICollection<WorkflowStep> Steps { get; set; } = new List<WorkflowStep>();
}

public class WorkflowStep
{
    public int Id { get; set; }
    public int WorkflowId { get; set; }
    public Workflow? Workflow { get; set; }
    public int StepOrder { get; set; }
    [MaxLength(80)] public string StepKey { get; set; } = "";
    [MaxLength(160)] public string Name { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "agent"; // agent | approval | manual | fee
    [MaxLength(20)] public string? AgentId { get; set; }
    [MaxLength(40)] public string? ApproverRole { get; set; }
    [MaxLength(300)] public string? TaskDescription { get; set; }
    public string? InputContractJson { get; set; }
    [MaxLength(80)] public string? OutputKey { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<WorkflowAgentMapping> AgentMappings { get; set; } = new List<WorkflowAgentMapping>();
}

public class WorkflowAgentMapping
{
    public int Id { get; set; }
    public int WorkflowId { get; set; }
    public Workflow? Workflow { get; set; }
    public int WorkflowStepId { get; set; }
    public WorkflowStep? Step { get; set; }
    [MaxLength(20)] public string AgentId { get; set; } = "";
    [MaxLength(40)] public string MappingRole { get; set; } = "executor";
}

public class WorkflowExecution
{
    public Guid Id { get; set; } = Guid.NewGuid();
    [MaxLength(40)] public string CaseNumber { get; set; } = "";
    public int WorkflowId { get; set; }
    public Workflow? Workflow { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public Guid StartedByUserId { get; set; }
    public User? StartedBy { get; set; }
    [MaxLength(30)] public string Status { get; set; } = "InProgress"; // InProgress | WaitingApproval | WaitingManual | Completed | Rejected | Cancelled
    public int CurrentStepOrder { get; set; } = 1;
    public string InputsJson { get; set; } = "{}";
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public ICollection<TaskItem> Tasks { get; set; } = new List<TaskItem>();
    public ICollection<ApprovalRequest> ApprovalRequests { get; set; } = new List<ApprovalRequest>();
    public ICollection<EvidenceRecord> Evidence { get; set; } = new List<EvidenceRecord>();
}

public class TaskItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ExecutionId { get; set; }
    public WorkflowExecution? Execution { get; set; }
    public int WorkflowStepId { get; set; }
    public WorkflowStep? Step { get; set; }
    [MaxLength(20)] public string? AgentId { get; set; }
    [MaxLength(160)] public string Title { get; set; } = "";
    [MaxLength(20)] public string Kind { get; set; } = "agent";
    [MaxLength(30)] public string Status { get; set; } = "Pending"; // Pending | InProgress | WaitingApproval | WaitingManual | Completed | Failed | Rejected
    public Guid? AssignedToUserId { get; set; }
    public string? InputJson { get; set; }
    public string? OutputJson { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<TaskAssignment> Assignments { get; set; } = new List<TaskAssignment>();
    public ICollection<TaskExecutionLog> Logs { get; set; } = new List<TaskExecutionLog>();
    public ICollection<TaskResult> Results { get; set; } = new List<TaskResult>();
}

public class TaskAssignment
{
    public int Id { get; set; }
    public Guid TaskId { get; set; }
    public TaskItem? Task { get; set; }
    public Guid? AssigneeUserId { get; set; }
    public User? AssigneeUser { get; set; }
    [MaxLength(20)] public string? AgentId { get; set; }
    public Guid AssignedByUserId { get; set; }
    [MaxLength(500)] public string? Notes { get; set; }
    public DateTime AssignedAt { get; set; }
}

public class TaskExecutionLog
{
    public long Id { get; set; }
    public Guid TaskId { get; set; }
    public TaskItem? Task { get; set; }
    [MaxLength(20)] public string Level { get; set; } = "Info";
    public string Message { get; set; } = "";
    public string? DetailJson { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class TaskResult
{
    public int Id { get; set; }
    public Guid TaskId { get; set; }
    public TaskItem? Task { get; set; }
    public string ResultJson { get; set; } = "{}";
    public string? Summary { get; set; }
    [MaxLength(80)] public string? ModelName { get; set; }
    public int? TokensUsed { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class KnowledgeBase
{
    public int Id { get; set; }
    [MaxLength(120)] public string Name { get; set; } = "";
    [MaxLength(500)] public string? Description { get; set; }
    [MaxLength(40)] public string Scope { get; set; } = "organisation";
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public ICollection<KnowledgeDocument> Documents { get; set; } = new List<KnowledgeDocument>();
}

public class KnowledgeDocument
{
    public int Id { get; set; }
    public int KnowledgeBaseId { get; set; }
    public KnowledgeBase? KnowledgeBase { get; set; }
    [MaxLength(200)] public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    [MaxLength(40)] public string SourceType { get; set; } = "text";
    [MaxLength(200)] public string? FileName { get; set; }
    public Guid? UploadedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public ICollection<DocumentChunk> Chunks { get; set; } = new List<DocumentChunk>();
}

public class DocumentChunk
{
    public long Id { get; set; }
    public int DocumentId { get; set; }
    public KnowledgeDocument? Document { get; set; }
    public int ChunkIndex { get; set; }
    public string Content { get; set; } = "";
    public int TokenCount { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ApprovalRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ExecutionId { get; set; }
    public WorkflowExecution? Execution { get; set; }
    public Guid TaskId { get; set; }
    public TaskItem? Task { get; set; }
    public int WorkflowStepId { get; set; }
    public WorkflowStep? Step { get; set; }
    [MaxLength(40)] public string ApproverRole { get; set; } = "CEO";
    [MaxLength(200)] public string Title { get; set; } = "";
    public string? Summary { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "Pending"; // Pending | Approved | Rejected
    public DateTime CreatedAt { get; set; }
    public DateTime? DecidedAt { get; set; }
    public ICollection<ApprovalDecision> Decisions { get; set; } = new List<ApprovalDecision>();
}

public class ApprovalDecision
{
    public int Id { get; set; }
    public Guid ApprovalRequestId { get; set; }
    public ApprovalRequest? ApprovalRequest { get; set; }
    public Guid DecidedByUserId { get; set; }
    public User? DecidedBy { get; set; }
    [MaxLength(20)] public string Decision { get; set; } = "Approved";
    [MaxLength(2000)] public string? Comment { get; set; }
    public DateTime DecidedAt { get; set; }
}

public class EvidenceRecord
{
    public long Id { get; set; }
    public Guid ExecutionId { get; set; }
    public WorkflowExecution? Execution { get; set; }
    public Guid? TaskId { get; set; }
    public TaskItem? Task { get; set; }
    public int? WorkflowStepId { get; set; }
    public Guid RecordedByUserId { get; set; }
    public User? RecordedBy { get; set; }
    [MaxLength(40)] public string EvidenceType { get; set; } = "USER_RECORDED_NOT_INDEPENDENTLY_VERIFIED";
    [MaxLength(200)] public string Title { get; set; } = "";
    public string Content { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public class AgentPerformance
{
    public int Id { get; set; }
    [MaxLength(20)] public string AgentId { get; set; } = "";
    public DateTime PeriodStart { get; set; }
    public DateTime PeriodEnd { get; set; }
    public int TasksCompleted { get; set; }
    public int TasksFailed { get; set; }
    public int TotalTokens { get; set; }
    public long TotalLatencyMs { get; set; }
    public double SuccessRate { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class ModelUsage
{
    public long Id { get; set; }
    [MaxLength(20)] public string? AgentId { get; set; }
    public Guid? UserId { get; set; }
    [MaxLength(80)] public string ModelName { get; set; } = "";
    public int PromptTokens { get; set; }
    public int CompletionTokens { get; set; }
    public int TotalTokens { get; set; }
    public long LatencyMs { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ModelExecutionLog
{
    public long Id { get; set; }
    [MaxLength(20)] public string? AgentId { get; set; }
    public Guid? TaskId { get; set; }
    [MaxLength(80)] public string ModelName { get; set; } = "";
    public string? RequestJson { get; set; }
    public string? ResponseJson { get; set; }
    [MaxLength(20)] public string Status { get; set; } = "Success";
    public string? ErrorMessage { get; set; }
    public long DurationMs { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AuditLog
{
    public long Id { get; set; }
    public Guid? UserId { get; set; }
    [MaxLength(80)] public string Action { get; set; } = "";
    [MaxLength(60)] public string EntityType { get; set; } = "";
    [MaxLength(80)] public string? EntityId { get; set; }
    public string? DetailJson { get; set; }
    [MaxLength(60)] public string? IpAddress { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ErrorLog
{
    public long Id { get; set; }
    public Guid? UserId { get; set; }
    [MaxLength(120)] public string Source { get; set; } = "";
    public string Message { get; set; } = "";
    public string? StackTrace { get; set; }
    [MaxLength(300)] public string? Path { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Customer
{
    public int Id { get; set; }
    [MaxLength(160)] public string Name { get; set; } = "";
    [MaxLength(160)] public string? Email { get; set; }
    [MaxLength(40)] public string? Phone { get; set; }
    [MaxLength(80)] public string? City { get; set; }
    [MaxLength(80)] public string? Country { get; set; }
    [MaxLength(30)] public string Status { get; set; } = "Active";
    public string? Notes { get; set; }
    public Guid CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class UserAgentProfile
{
    public int Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public int AgentRefId { get; set; }
    public AIAgent? Agent { get; set; }
    [MaxLength(120)] public string? CustomName { get; set; }
    public string? CustomResponsibilities { get; set; }
    public string? CustomInstructions { get; set; }
    public string? BusinessKnowledge { get; set; }
    [MaxLength(120)] public string? PreferredModel { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class AgentVoiceSetting
{
    public int Id { get; set; }
    public int AgentRefId { get; set; }
    public AIAgent? Agent { get; set; }
    public Guid? UserId { get; set; }
    [MaxLength(20)] public string GenderPreference { get; set; } = "Female";
    [MaxLength(80)] public string VoiceId { get; set; } = "alloy";
    [MaxLength(20)] public string Language { get; set; } = "en";
    [MaxLength(30)] public string AccentLocale { get; set; } = "en-US";
    public double SpeakingSpeed { get; set; } = 1.0;
    public double Pitch { get; set; } = 1.0;
    [MaxLength(40)] public string ResponseTone { get; set; } = "Professional";
    public bool VoiceEnabled { get; set; } = true;
    public DateTime UpdatedAt { get; set; }
}

public class AgentMemory
{
    public long Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public int AgentRefId { get; set; }
    public AIAgent? Agent { get; set; }
    [MaxLength(120)] public string MemoryKey { get; set; } = "";
    public string MemoryValue { get; set; } = "";
    [MaxLength(60)] public string Category { get; set; } = "General";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class ModelConfiguration
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(60)] public string Provider { get; set; } = "Ollama";
    [MaxLength(300)] public string EndpointUrl { get; set; } = "http://localhost:11434";
    [MaxLength(120)] public string ModelIdentifier { get; set; } = "qwen3:4b";
    [MaxLength(60)] public string? ModelVersion { get; set; }
    public int ContextLength { get; set; } = 8192;
    public double Temperature { get; set; } = 0.3;
    public double TopP { get; set; } = 0.9;
    public int MaxTokens { get; set; } = 1024;
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class VoiceProviderConfiguration
{
    public int Id { get; set; }
    [MaxLength(100)] public string Name { get; set; } = "";
    [MaxLength(40)] public string ProviderType { get; set; } = "Browser";
    [MaxLength(300)] public string? SttEndpoint { get; set; }
    [MaxLength(300)] public string? TtsEndpoint { get; set; }
    [MaxLength(20)] public string DefaultLanguage { get; set; } = "en-US";
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class UserWorkflowAssignment
{
    public int Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public int WorkflowId { get; set; }
    public Workflow? Workflow { get; set; }
    public int? AssignedAgentRefId { get; set; }
    [MaxLength(40)] public string TriggerType { get; set; } = "Manual";
    [MaxLength(80)] public string? ScheduleCron { get; set; }
    public string? CustomConfigJson { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime AssignedAt { get; set; }
}

public class LocalRuntimeDevice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public User? User { get; set; }
    [MaxLength(120)] public string DeviceName { get; set; } = "My PC";
    [MaxLength(120)] public string TokenHash { get; set; } = "";
    [MaxLength(120)] public string? OsInfo { get; set; }
    [MaxLength(120)] public string DefaultModel { get; set; } = "qwen3:4b";
    public bool OllamaReachable { get; set; }
    public string? InstalledModelsJson { get; set; }
    public bool IsRevoked { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastHeartbeatAt { get; set; }
}

public class LocalRuntimeTask
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public Guid? DeviceId { get; set; }
    [MaxLength(80)] public string TaskType { get; set; } = "qwen.chat";
    [MaxLength(120)] public string Model { get; set; } = "qwen3:4b";
    public string RequestJson { get; set; } = "";
    public string? ResponseJson { get; set; }
    [MaxLength(30)] public string Status { get; set; } = "Queued";
    public string? ErrorMessage { get; set; }
    public long DurationMs { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ClaimedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}
