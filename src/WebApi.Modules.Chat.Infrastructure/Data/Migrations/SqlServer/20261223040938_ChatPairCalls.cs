using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class ChatPairCalls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "pair_call_records",
                schema: "chat",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    PairId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Hosted = table.Column<bool>(type: "bit", nullable: false),
                    StartedBy = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    StartedByName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Peak = table.Column<int>(type: "int", nullable: false),
                    Present = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pair_call_records", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_pair_call_records_TenantId",
                schema: "chat",
                table: "pair_call_records",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_pair_call_records_TenantId_PairId_StartedAt",
                schema: "chat",
                table: "pair_call_records",
                columns: new[] { "TenantId", "PairId", "StartedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pair_call_records",
                schema: "chat");
        }
    }
}
