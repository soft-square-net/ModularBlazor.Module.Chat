using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.PostgreSql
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
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PairId = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Direction = table.Column<int>(type: "integer", nullable: false),
                    UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RespondedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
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
