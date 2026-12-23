using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class ChatCallGuests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "chat_external_call_guests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PairId = table.Column<string>(type: "NVARCHAR2(40)", maxLength: 40, nullable: false),
                    Direction = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    UserId = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "NVARCHAR2(100)", maxLength: 100, nullable: false),
                    Status = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    RespondedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_external_call_guests", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_call_guests_TenantId",
                table: "chat_external_call_guests",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_call_guests_TenantId_PairId_Direction",
                table: "chat_external_call_guests",
                columns: new[] { "TenantId", "PairId", "Direction" });

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_call_guests_TenantId_UserId_Direction",
                table: "chat_external_call_guests",
                columns: new[] { "TenantId", "UserId", "Direction" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chat_external_call_guests");
        }
    }
}
