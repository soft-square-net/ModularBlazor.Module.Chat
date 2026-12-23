using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class ChatPairCallHandover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "HandoverPending",
                table: "chat_pair_call_records",
                type: "tinyint(1)",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_chat_pair_call_records_TenantId_HandoverPending",
                table: "chat_pair_call_records",
                columns: new[] { "TenantId", "HandoverPending" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_chat_pair_call_records_TenantId_HandoverPending",
                table: "chat_pair_call_records");

            migrationBuilder.DropColumn(
                name: "HandoverPending",
                table: "chat_pair_call_records");
        }
    }
}
