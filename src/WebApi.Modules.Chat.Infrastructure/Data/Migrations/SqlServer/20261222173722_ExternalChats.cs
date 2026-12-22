using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class ExternalChats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_conversations_Key",
                schema: "chat",
                table: "conversations");

            migrationBuilder.AddColumn<string>(
                name: "ExternalId",
                schema: "chat",
                table: "messages",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "PeerPending",
                schema: "chat",
                table: "messages",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PeerName",
                schema: "chat",
                table: "conversations",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PeerTenantId",
                schema: "chat",
                table: "conversations",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PeerUserId",
                schema: "chat",
                table: "conversations",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "external_blocks",
                schema: "chat",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    BlockedTenantId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    BlockedUserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_blocks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "external_invitations",
                schema: "chat",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    PairId = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Direction = table.Column<int>(type: "int", nullable: false),
                    LocalUserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    OtherTenantId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    OtherUserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    OtherName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RespondedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_invitations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "external_policy",
                schema: "chat",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Enabled = table.Column<bool>(type: "bit", nullable: false),
                    Mode = table.Column<int>(type: "int", nullable: false),
                    TenantsCsv = table.Column<string>(type: "nvarchar(1500)", maxLength: 1500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_policy", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "profiles",
                schema: "chat",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Handle = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Discoverable = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_profiles", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_messages_ConversationId_ExternalId",
                schema: "chat",
                table: "messages",
                columns: new[] { "ConversationId", "ExternalId" });

            migrationBuilder.CreateIndex(
                name: "IX_conversations_TenantId_Key",
                schema: "chat",
                table: "conversations",
                columns: new[] { "TenantId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_external_blocks_TenantId",
                schema: "chat",
                table: "external_blocks",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_external_blocks_TenantId_UserId_BlockedTenantId_BlockedUserId",
                schema: "chat",
                table: "external_blocks",
                columns: new[] { "TenantId", "UserId", "BlockedTenantId", "BlockedUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_external_invitations_LocalUserId",
                schema: "chat",
                table: "external_invitations",
                column: "LocalUserId");

            migrationBuilder.CreateIndex(
                name: "IX_external_invitations_TenantId",
                schema: "chat",
                table: "external_invitations",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_external_invitations_TenantId_PairId_Direction",
                schema: "chat",
                table: "external_invitations",
                columns: new[] { "TenantId", "PairId", "Direction" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_external_policy_TenantId",
                schema: "chat",
                table: "external_policy",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_profiles_TenantId",
                schema: "chat",
                table: "profiles",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_profiles_TenantId_Handle",
                schema: "chat",
                table: "profiles",
                columns: new[] { "TenantId", "Handle" });

            migrationBuilder.CreateIndex(
                name: "IX_profiles_TenantId_UserId",
                schema: "chat",
                table: "profiles",
                columns: new[] { "TenantId", "UserId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "external_blocks",
                schema: "chat");

            migrationBuilder.DropTable(
                name: "external_invitations",
                schema: "chat");

            migrationBuilder.DropTable(
                name: "external_policy",
                schema: "chat");

            migrationBuilder.DropTable(
                name: "profiles",
                schema: "chat");

            migrationBuilder.DropIndex(
                name: "IX_messages_ConversationId_ExternalId",
                schema: "chat",
                table: "messages");

            migrationBuilder.DropIndex(
                name: "IX_conversations_TenantId_Key",
                schema: "chat",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                schema: "chat",
                table: "messages");

            migrationBuilder.DropColumn(
                name: "PeerPending",
                schema: "chat",
                table: "messages");

            migrationBuilder.DropColumn(
                name: "PeerName",
                schema: "chat",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "PeerTenantId",
                schema: "chat",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "PeerUserId",
                schema: "chat",
                table: "conversations");

            migrationBuilder.CreateIndex(
                name: "IX_conversations_Key",
                schema: "chat",
                table: "conversations",
                column: "Key",
                unique: true);
        }
    }
}
