using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ChoiApp.Server.Migrations
{
    /// <inheritdoc />
    public partial class AddLocalRuntimeDevicesAndTasks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LocalRuntimeDevices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    TokenHash = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    OsInfo = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    DefaultModel = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    OllamaReachable = table.Column<bool>(type: "bit", nullable: false),
                    InstalledModelsJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    IsRevoked = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    LastHeartbeatAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocalRuntimeDevices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LocalRuntimeDevices_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LocalRuntimeTasks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    TaskType = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Model = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    RequestJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ResponseJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ErrorMessage = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DurationMs = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ClaimedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LocalRuntimeTasks", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LocalRuntimeDevices_TokenHash",
                table: "LocalRuntimeDevices",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LocalRuntimeDevices_UserId",
                table: "LocalRuntimeDevices",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_LocalRuntimeTasks_UserId_Status_CreatedAt",
                table: "LocalRuntimeTasks",
                columns: new[] { "UserId", "Status", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LocalRuntimeDevices");

            migrationBuilder.DropTable(
                name: "LocalRuntimeTasks");
        }
    }
}
