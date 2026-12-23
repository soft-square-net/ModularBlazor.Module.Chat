using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class ChatPairCallHandover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HandoverPending",
                schema: "chat",
                table: "pair_call_records",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_pair_call_records_TenantId_HandoverPending",
                schema: "chat",
                table: "pair_call_records",
                columns: new[] { "TenantId", "HandoverPending" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_pair_call_records_TenantId_HandoverPending",
                schema: "chat",
                table: "pair_call_records");

            migrationBuilder.DropColumn(
                name: "HandoverPending",
                schema: "chat",
                table: "pair_call_records");
        }
    }
}
