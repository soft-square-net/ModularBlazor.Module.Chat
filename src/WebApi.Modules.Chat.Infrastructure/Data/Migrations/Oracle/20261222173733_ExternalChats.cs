using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class ExternalChats : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_chat_conversations_Key",
                table: "chat_conversations");

            migrationBuilder.AddColumn<string>(
                name: "ExternalId",
                table: "chat_messages",
                type: "NVARCHAR2(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "PeerPending",
                table: "chat_messages",
                type: "BOOLEAN",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "PeerName",
                table: "chat_conversations",
                type: "NVARCHAR2(120)",
                maxLength: 120,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PeerTenantId",
                table: "chat_conversations",
                type: "NVARCHAR2(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PeerUserId",
                table: "chat_conversations",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "chat_external_blocks",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    BlockedTenantId = table.Column<string>(type: "NVARCHAR2(100)", maxLength: 100, nullable: false),
                    BlockedUserId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_external_blocks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "chat_external_invitations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PairId = table.Column<string>(type: "NVARCHAR2(40)", maxLength: 40, nullable: false),
                    Direction = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    LocalUserId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    OtherTenantId = table.Column<string>(type: "NVARCHAR2(100)", maxLength: 100, nullable: false),
                    OtherUserId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    OtherName = table.Column<string>(type: "NVARCHAR2(120)", maxLength: 120, nullable: false),
                    Note = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: false),
                    Status = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    RespondedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_external_invitations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "chat_external_policy",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Enabled = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    Mode = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    TenantsCsv = table.Column<string>(type: "NVARCHAR2(1500)", maxLength: 1500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_external_policy", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "chat_profiles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    Handle = table.Column<string>(type: "NVARCHAR2(30)", maxLength: 30, nullable: false),
                    Discoverable = table.Column<bool>(type: "BOOLEAN", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_profiles", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_chat_messages_ConversationId_ExternalId",
                table: "chat_messages",
                columns: new[] { "ConversationId", "ExternalId" });

            migrationBuilder.CreateIndex(
                name: "IX_chat_conversations_TenantId_Key",
                table: "chat_conversations",
                columns: new[] { "TenantId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_blocks_TenantId",
                table: "chat_external_blocks",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_blocks_TenantId_UserId_BlockedTenantId_BlockedUserId",
                table: "chat_external_blocks",
                columns: new[] { "TenantId", "UserId", "BlockedTenantId", "BlockedUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_invitations_LocalUserId",
                table: "chat_external_invitations",
                column: "LocalUserId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_invitations_TenantId",
                table: "chat_external_invitations",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_invitations_TenantId_PairId_Direction",
                table: "chat_external_invitations",
                columns: new[] { "TenantId", "PairId", "Direction" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_policy_TenantId",
                table: "chat_external_policy",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_profiles_TenantId",
                table: "chat_profiles",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_profiles_TenantId_Handle",
                table: "chat_profiles",
                columns: new[] { "TenantId", "Handle" });

            migrationBuilder.CreateIndex(
                name: "IX_chat_profiles_TenantId_UserId",
                table: "chat_profiles",
                columns: new[] { "TenantId", "UserId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chat_external_blocks");

            migrationBuilder.DropTable(
                name: "chat_external_invitations");

            migrationBuilder.DropTable(
                name: "chat_external_policy");

            migrationBuilder.DropTable(
                name: "chat_profiles");

            migrationBuilder.DropIndex(
                name: "IX_chat_messages_ConversationId_ExternalId",
                table: "chat_messages");

            migrationBuilder.DropIndex(
                name: "IX_chat_conversations_TenantId_Key",
                table: "chat_conversations");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "PeerPending",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "PeerName",
                table: "chat_conversations");

            migrationBuilder.DropColumn(
                name: "PeerTenantId",
                table: "chat_conversations");

            migrationBuilder.DropColumn(
                name: "PeerUserId",
                table: "chat_conversations");

            migrationBuilder.CreateIndex(
                name: "IX_chat_conversations_Key",
                table: "chat_conversations",
                column: "Key",
                unique: true);
        }
    }
}
