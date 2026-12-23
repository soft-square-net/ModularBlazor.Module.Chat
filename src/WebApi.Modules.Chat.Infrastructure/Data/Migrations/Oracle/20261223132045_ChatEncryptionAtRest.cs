using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class ChatEncryptionAtRest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Note",
                table: "chat_reports",
                type: "NVARCHAR2(900)",
                maxLength: 900,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "AttachmentsJson",
                table: "chat_messages",
                type: "NCLOB",
                maxLength: 3000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(2000)",
                oldMaxLength: 2000);

            migrationBuilder.AddColumn<int>(
                name: "KeyVersion",
                table: "chat_messages",
                type: "NUMBER(10)",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AlterColumn<string>(
                name: "LastMessagePreview",
                table: "chat_conversations",
                type: "NVARCHAR2(600)",
                maxLength: 600,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(101)",
                oldMaxLength: 101);

            migrationBuilder.CreateTable(
                name: "chat_data_keys",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Version = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Wrapped = table.Column<string>(type: "NVARCHAR2(500)", maxLength: 500, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_data_keys", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "chat_encryption_settings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Enabled = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    ActiveKeyVersion = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    EnabledAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    EnabledBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    BackfillDone = table.Column<bool>(type: "BOOLEAN", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_encryption_settings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_chat_data_keys_TenantId",
                table: "chat_data_keys",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_data_keys_TenantId_Version",
                table: "chat_data_keys",
                columns: new[] { "TenantId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_encryption_settings_TenantId",
                table: "chat_encryption_settings",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chat_data_keys");

            migrationBuilder.DropTable(
                name: "chat_encryption_settings");

            migrationBuilder.DropColumn(
                name: "KeyVersion",
                table: "chat_messages");

            migrationBuilder.AlterColumn<string>(
                name: "Note",
                table: "chat_reports",
                type: "NVARCHAR2(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(900)",
                oldMaxLength: 900);

            migrationBuilder.AlterColumn<string>(
                name: "AttachmentsJson",
                table: "chat_messages",
                type: "NVARCHAR2(2000)",
                maxLength: 2000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "NCLOB",
                oldMaxLength: 3000);

            migrationBuilder.AlterColumn<string>(
                name: "LastMessagePreview",
                table: "chat_conversations",
                type: "NVARCHAR2(101)",
                maxLength: 101,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(600)",
                oldMaxLength: 600);
        }
    }
}
