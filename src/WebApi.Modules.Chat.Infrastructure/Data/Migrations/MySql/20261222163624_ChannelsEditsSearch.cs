using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.MySql
{
    /// <inheritdoc />
    public partial class ChannelsEditsSearch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DeletedAt",
                table: "chat_messages",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "EditedAt",
                table: "chat_messages",
                type: "datetime(6)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MentionsCsv",
                table: "chat_messages",
                type: "varchar(1500)",
                maxLength: 1500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "chat_messages",
                type: "varchar(2000)",
                maxLength: 2000,
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DeletedAt",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "EditedAt",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "MentionsCsv",
                table: "chat_messages");

            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "chat_messages");
        }
    }
}
