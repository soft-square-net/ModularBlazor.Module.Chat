using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class ChatActivity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "chat_notices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    UserId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    ConversationId = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Seq = table.Column<long>(type: "NUMBER(19)", nullable: false),
                    Unread = table.Column<long>(type: "NUMBER(19)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    MailedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_notices", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_chat_notices_TenantId",
                table: "chat_notices",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_notices_TenantId_UserId_ConversationId",
                table: "chat_notices",
                columns: new[] { "TenantId", "UserId", "ConversationId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chat_notices");
        }
    }
}
