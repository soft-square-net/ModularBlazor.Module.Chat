using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.Oracle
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
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    PairId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Hosted = table.Column<bool>(type: "BOOLEAN", nullable: false),
                    StartedBy = table.Column<string>(type: "NVARCHAR2(300)", maxLength: 300, nullable: true),
                    StartedByName = table.Column<string>(type: "NVARCHAR2(100)", maxLength: 100, nullable: true),
                    StartedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    EndedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    Peak = table.Column<int>(type: "NUMBER(10)", nullable: false),
                    Present = table.Column<int>(type: "NUMBER(10)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_chat_pair_call_records", x => x.Id);
                });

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
