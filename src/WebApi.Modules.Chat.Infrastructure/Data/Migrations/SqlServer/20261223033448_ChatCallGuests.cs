using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class ChatCallGuests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "external_call_guests",
                schema: "chat",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    PairId = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Direction = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RespondedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_call_guests", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_external_call_guests_TenantId",
                schema: "chat",
                table: "external_call_guests",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_external_call_guests_TenantId_PairId_Direction",
                schema: "chat",
                table: "external_call_guests",
                columns: new[] { "TenantId", "PairId", "Direction" });

            migrationBuilder.CreateIndex(
                name: "IX_external_call_guests_TenantId_UserId_Direction",
                schema: "chat",
                table: "external_call_guests",
                columns: new[] { "TenantId", "UserId", "Direction" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "external_call_guests",
                schema: "chat");
        }
    }
}
