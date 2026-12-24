using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChoiApp.Server.Migrations
{
    /// <inheritdoc />
    public partial class AddUserAgentVoiceModelWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AgentMemories",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AgentRefId = table.Column<int>(type: "int", nullable: false),
                    MemoryKey = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    MemoryValue = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Category = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentMemories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgentMemories_AIAgents_AgentRefId",
                        column: x => x.AgentRefId,
                        principalTable: "AIAgents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AgentMemories_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AgentVoiceSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AgentRefId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    GenderPreference = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    VoiceId = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Language = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    AccentLocale = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SpeakingSpeed = table.Column<double>(type: "float", nullable: false),
                    Pitch = table.Column<double>(type: "float", nullable: false),
                    ResponseTone = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    VoiceEnabled = table.Column<bool>(type: "bit", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentVoiceSettings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgentVoiceSettings_AIAgents_AgentRefId",
                        column: x => x.AgentRefId,
                        principalTable: "AIAgents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ModelConfigurations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    EndpointUrl = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    ModelIdentifier = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    ModelVersion = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: true),
                    ContextLength = table.Column<int>(type: "int", nullable: false),
                    Temperature = table.Column<double>(type: "float", nullable: false),
                    TopP = table.Column<double>(type: "float", nullable: false),
                    MaxTokens = table.Column<int>(type: "int", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ModelConfigurations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UserAgentProfiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AgentRefId = table.Column<int>(type: "int", nullable: false),
                    CustomName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    CustomResponsibilities = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CustomInstructions = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    BusinessKnowledge = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PreferredModel = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserAgentProfiles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserAgentProfiles_AIAgents_AgentRefId",
                        column: x => x.AgentRefId,
                        principalTable: "AIAgents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_UserAgentProfiles_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "UserWorkflowAssignments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    WorkflowId = table.Column<int>(type: "int", nullable: false),
                    AssignedAgentRefId = table.Column<int>(type: "int", nullable: true),
                    TriggerType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    ScheduleCron = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    CustomConfigJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    AssignedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserWorkflowAssignments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserWorkflowAssignments_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_UserWorkflowAssignments_Workflows_WorkflowId",
                        column: x => x.WorkflowId,
                        principalTable: "Workflows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "VoiceProviderConfigurations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ProviderType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    SttEndpoint = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    TtsEndpoint = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    DefaultLanguage = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VoiceProviderConfigurations", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AgentMemories_AgentRefId",
                table: "AgentMemories",
                column: "AgentRefId");

            migrationBuilder.CreateIndex(
                name: "IX_AgentMemories_UserId_AgentRefId_MemoryKey",
                table: "AgentMemories",
                columns: new[] { "UserId", "AgentRefId", "MemoryKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentVoiceSettings_AgentRefId_UserId",
                table: "AgentVoiceSettings",
                columns: new[] { "AgentRefId", "UserId" },
                unique: true,
                filter: "[UserId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_UserAgentProfiles_AgentRefId",
                table: "UserAgentProfiles",
                column: "AgentRefId");

            migrationBuilder.CreateIndex(
                name: "IX_UserAgentProfiles_UserId_AgentRefId",
                table: "UserAgentProfiles",
                columns: new[] { "UserId", "AgentRefId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserWorkflowAssignments_UserId_WorkflowId",
                table: "UserWorkflowAssignments",
                columns: new[] { "UserId", "WorkflowId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserWorkflowAssignments_WorkflowId",
                table: "UserWorkflowAssignments",
                column: "WorkflowId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AgentMemories");

            migrationBuilder.DropTable(
                name: "AgentVoiceSettings");

            migrationBuilder.DropTable(
                name: "ModelConfigurations");

            migrationBuilder.DropTable(
                name: "UserAgentProfiles");

            migrationBuilder.DropTable(
                name: "UserWorkflowAssignments");

            migrationBuilder.DropTable(
                name: "VoiceProviderConfigurations");
        }
    }
}
