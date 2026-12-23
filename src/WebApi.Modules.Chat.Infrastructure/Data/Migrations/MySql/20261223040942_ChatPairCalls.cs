using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class ChatPairCalls : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "chat_pair_call_records",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PairId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Hosted = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    StartedBy = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true),
                    StartedByName = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    StartedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Peak = table.Column<int>(type: "int", nullable: false),
                    Present = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_pair_call_records", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_chat_pair_call_records_TenantId",
                table: "chat_pair_call_records",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_chat_pair_call_records_TenantId_PairId_StartedAt",
                table: "chat_pair_call_records",
                columns: new[] { "TenantId", "PairId", "StartedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "chat_pair_call_records");
        }
    }
}
