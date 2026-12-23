using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class ChatReportPeerOutcome : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PeerOutcome",
                table: "chat_reports",
                type: "NVARCHAR2(12)",
                maxLength: 12,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PeerOutcome",
                table: "chat_reports");
        }
    }
}
