using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class ChatModeration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "chat_audit",
                columns: table => new
                {
                    Id = table.Column<long>(type: "NUMBER(19)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Action = table.Column<string>(type: "NVARCHAR2(40)", maxLength: 40, nullable: false),
                    ActorId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    Target = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: false),
                    Reason = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: false),
                    At = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_audit", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "chat_erase_requests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    Erased = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_erase_requests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "chat_holds",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Scope = table.Column<string>(type: "NVARCHAR2(12)", maxLength: 12, nullable: false),
                    Target = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    Reason = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: false),
                    CreatedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    ReleasedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: true),
                    ReleasedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_holds", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "chat_reports",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    ConversationId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Seq = table.Column<long>(type: "NUMBER(19)", nullable: false),
                    SenderId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    ReporterId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    Reason = table.Column<string>(type: "NVARCHAR2(20)", maxLength: 20, nullable: false),
                    Note = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: false),
                    TextCopy = table.Column<string>(type: "NVARCHAR2(2000)", maxLength: 2000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    Status = table.Column<string>(type: "NVARCHAR2(12)", maxLength: 12, nullable: false),
                    ResolvedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    ResolutionNote = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_reports", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_chat_audit_TenantId",
                table: "chat_audit",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_audit_TenantId_At",
                table: "chat_audit",
                columns: new[] { "TenantId", "At" });

            migrationBuilder.CreateIndex(
                name: "IX_chat_erase_requests_TenantId",
                table: "chat_erase_requests",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_erase_requests_TenantId_UserId_CompletedAt",
                table: "chat_erase_requests",
                columns: new[] { "TenantId", "UserId", "CompletedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_chat_holds_TenantId",
                table: "chat_holds",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_holds_TenantId_ReleasedAt",
                table: "chat_holds",
                columns: new[] { "TenantId", "ReleasedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_chat_reports_TenantId",
                table: "chat_reports",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_reports_TenantId_ReporterId_ConversationId_Seq",
                table: "chat_reports",
                columns: new[] { "TenantId", "ReporterId", "ConversationId", "Seq" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_reports_TenantId_Status",
                table: "chat_reports",
                columns: new[] { "TenantId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chat_audit");

            migrationBuilder.DropTable(
                name: "chat_erase_requests");

            migrationBuilder.DropTable(
                name: "chat_holds");

            migrationBuilder.DropTable(
                name: "chat_reports");
        }
    }
}
