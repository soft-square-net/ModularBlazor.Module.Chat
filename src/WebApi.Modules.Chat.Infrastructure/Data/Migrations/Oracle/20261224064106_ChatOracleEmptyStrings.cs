using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Chat.Infrastructure.Data.Migrations.Oracle
{
    /// <inheritdoc />
    public partial class ChatOracleEmptyStrings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_chat_reports_TenantId_ReporterId_ConversationId_Seq",
                table: "chat_reports");

            migrationBuilder.DropIndex(
                name: "IX_chat_profiles_TenantId_UserId",
                table: "chat_profiles");

            migrationBuilder.DropIndex(
                name: "IX_chat_notices_TenantId_UserId_ConversationId",
                table: "chat_notices");

            migrationBuilder.DropIndex(
                name: "IX_chat_members_ConversationId_UserId",
                table: "chat_members");

            migrationBuilder.DropIndex(
                name: "IX_chat_external_invitations_TenantId_PairId_Direction",
                table: "chat_external_invitations");

            migrationBuilder.DropIndex(
                name: "IX_chat_external_blocks_TenantId_UserId_BlockedTenantId_BlockedUserId",
                table: "chat_external_blocks");

            migrationBuilder.DropIndex(
                name: "IX_chat_conversations_TenantId_Key",
                table: "chat_conversations");

            // Oracle refuses to change NVARCHAR2 to NCLOB in place (ORA-22858): add a NCLOB column, copy, drop the old one, take its name.
            migrationBuilder.Sql("ALTER TABLE \"chat_reports\" ADD (\"TextCopy_new\" NCLOB)");
            migrationBuilder.Sql("UPDATE \"chat_reports\" SET \"TextCopy_new\" = TO_NCLOB(\"TextCopy\")");
            migrationBuilder.Sql("ALTER TABLE \"chat_reports\" DROP COLUMN \"TextCopy\"");
            migrationBuilder.Sql("ALTER TABLE \"chat_reports\" RENAME COLUMN \"TextCopy_new\" TO \"TextCopy\"");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "chat_reports",
                type: "NVARCHAR2(12)",
                maxLength: 12,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(12)",
                oldMaxLength: 12);

            migrationBuilder.AlterColumn<string>(
                name: "SenderId",
                table: "chat_reports",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "ResolutionNote",
                table: "chat_reports",
                type: "NVARCHAR2(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "ReporterId",
                table: "chat_reports",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "Reason",
                table: "chat_reports",
                type: "NVARCHAR2(20)",
                maxLength: 20,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(20)",
                oldMaxLength: 20);

            migrationBuilder.AlterColumn<string>(
                name: "PeerOutcome",
                table: "chat_reports",
                type: "NVARCHAR2(12)",
                maxLength: 12,
                nullable: true,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(12)",
                oldMaxLength: 12,
                oldDefaultValue: "");

            migrationBuilder.AlterColumn<string>(
                name: "Note",
                table: "chat_reports",
                type: "NVARCHAR2(900)",
                maxLength: 900,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(900)",
                oldMaxLength: 900);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "chat_profiles",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "Handle",
                table: "chat_profiles",
                type: "NVARCHAR2(30)",
                maxLength: 30,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(30)",
                oldMaxLength: 30);

            migrationBuilder.AlterColumn<string>(
                name: "PairId",
                table: "chat_pair_call_records",
                type: "NVARCHAR2(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(64)",
                oldMaxLength: 64);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "chat_notices",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            // Oracle refuses to change NVARCHAR2 to NCLOB in place (ORA-22858): add a NCLOB column, copy, drop the old one, take its name.
            migrationBuilder.Sql("ALTER TABLE \"chat_messages\" ADD (\"Text_new\" NCLOB)");
            migrationBuilder.Sql("UPDATE \"chat_messages\" SET \"Text_new\" = TO_NCLOB(\"Text\")");
            migrationBuilder.Sql("ALTER TABLE \"chat_messages\" DROP COLUMN \"Text\"");
            migrationBuilder.Sql("ALTER TABLE \"chat_messages\" RENAME COLUMN \"Text_new\" TO \"Text\"");

            migrationBuilder.AlterColumn<string>(
                name: "SenderId",
                table: "chat_messages",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "SearchText",
                table: "chat_messages",
                type: "NVARCHAR2(2000)",
                maxLength: 2000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(2000)",
                oldMaxLength: 2000);

            migrationBuilder.AlterColumn<string>(
                name: "MentionsCsv",
                table: "chat_messages",
                type: "NVARCHAR2(1500)",
                maxLength: 1500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(1500)",
                oldMaxLength: 1500);

            migrationBuilder.AlterColumn<string>(
                name: "ExternalId",
                table: "chat_messages",
                type: "NVARCHAR2(40)",
                maxLength: 40,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(40)",
                oldMaxLength: 40);

            migrationBuilder.AlterColumn<string>(
                name: "AttachmentsJson",
                table: "chat_messages",
                type: "NCLOB",
                maxLength: 3000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NCLOB",
                oldMaxLength: 3000);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "chat_members",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "Target",
                table: "chat_holds",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "Scope",
                table: "chat_holds",
                type: "NVARCHAR2(12)",
                maxLength: 12,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(12)",
                oldMaxLength: 12);

            migrationBuilder.AlterColumn<string>(
                name: "Reason",
                table: "chat_holds",
                type: "NVARCHAR2(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "CreatedBy",
                table: "chat_holds",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "TenantsCsv",
                table: "chat_external_policy",
                type: "NVARCHAR2(1500)",
                maxLength: 1500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(1500)",
                oldMaxLength: 1500);

            migrationBuilder.AlterColumn<string>(
                name: "PairId",
                table: "chat_external_invitations",
                type: "NVARCHAR2(40)",
                maxLength: 40,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(40)",
                oldMaxLength: 40);

            migrationBuilder.AlterColumn<string>(
                name: "OtherUserId",
                table: "chat_external_invitations",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "OtherTenantId",
                table: "chat_external_invitations",
                type: "NVARCHAR2(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<string>(
                name: "OtherName",
                table: "chat_external_invitations",
                type: "NVARCHAR2(120)",
                maxLength: 120,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(120)",
                oldMaxLength: 120);

            migrationBuilder.AlterColumn<string>(
                name: "Note",
                table: "chat_external_invitations",
                type: "NVARCHAR2(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(200)",
                oldMaxLength: 200);

            migrationBuilder.AlterColumn<string>(
                name: "LocalUserId",
                table: "chat_external_invitations",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "chat_external_call_guests",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "PairId",
                table: "chat_external_call_guests",
                type: "NVARCHAR2(40)",
                maxLength: 40,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(40)",
                oldMaxLength: 40);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "chat_external_call_guests",
                type: "NVARCHAR2(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "chat_external_blocks",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "BlockedUserId",
                table: "chat_external_blocks",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "BlockedTenantId",
                table: "chat_external_blocks",
                type: "NVARCHAR2(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(100)",
                oldMaxLength: 100);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "chat_erase_requests",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "EnabledBy",
                table: "chat_encryption_settings",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "Wrapped",
                table: "chat_data_keys",
                type: "NVARCHAR2(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "LastMessagePreview",
                table: "chat_conversations",
                type: "NVARCHAR2(600)",
                maxLength: 600,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(600)",
                oldMaxLength: 600);

            migrationBuilder.AlterColumn<string>(
                name: "Key",
                table: "chat_conversations",
                type: "NVARCHAR2(300)",
                maxLength: 300,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(300)",
                oldMaxLength: 300);

            migrationBuilder.AlterColumn<string>(
                name: "CreatedBy",
                table: "chat_conversations",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "Target",
                table: "chat_audit",
                type: "NVARCHAR2(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(200)",
                oldMaxLength: 200);

            migrationBuilder.AlterColumn<string>(
                name: "Reason",
                table: "chat_audit",
                type: "NVARCHAR2(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "ActorId",
                table: "chat_audit",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128);

            migrationBuilder.AlterColumn<string>(
                name: "Action",
                table: "chat_audit",
                type: "NVARCHAR2(40)",
                maxLength: 40,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(40)",
                oldMaxLength: 40);

            migrationBuilder.CreateIndex(
                name: "IX_chat_reports_TenantId_ReporterId_ConversationId_Seq",
                table: "chat_reports",
                columns: new[] { "TenantId", "ReporterId", "ConversationId", "Seq" },
                unique: true,
                filter: "\"ReporterId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_chat_profiles_TenantId_UserId",
                table: "chat_profiles",
                columns: new[] { "TenantId", "UserId" },
                unique: true,
                filter: "\"UserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_chat_notices_TenantId_UserId_ConversationId",
                table: "chat_notices",
                columns: new[] { "TenantId", "UserId", "ConversationId" },
                unique: true,
                filter: "\"UserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_chat_members_ConversationId_UserId",
                table: "chat_members",
                columns: new[] { "ConversationId", "UserId" },
                unique: true,
                filter: "\"UserId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_invitations_TenantId_PairId_Direction",
                table: "chat_external_invitations",
                columns: new[] { "TenantId", "PairId", "Direction" },
                unique: true,
                filter: "\"PairId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_blocks_TenantId_UserId_BlockedTenantId_BlockedUserId",
                table: "chat_external_blocks",
                columns: new[] { "TenantId", "UserId", "BlockedTenantId", "BlockedUserId" },
                unique: true,
                filter: "\"BlockedTenantId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_chat_conversations_TenantId_Key",
                table: "chat_conversations",
                columns: new[] { "TenantId", "Key" },
                unique: true,
                filter: "\"Key\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_chat_reports_TenantId_ReporterId_ConversationId_Seq",
                table: "chat_reports");

            migrationBuilder.DropIndex(
                name: "IX_chat_profiles_TenantId_UserId",
                table: "chat_profiles");

            migrationBuilder.DropIndex(
                name: "IX_chat_notices_TenantId_UserId_ConversationId",
                table: "chat_notices");

            migrationBuilder.DropIndex(
                name: "IX_chat_members_ConversationId_UserId",
                table: "chat_members");

            migrationBuilder.DropIndex(
                name: "IX_chat_external_invitations_TenantId_PairId_Direction",
                table: "chat_external_invitations");

            migrationBuilder.DropIndex(
                name: "IX_chat_external_blocks_TenantId_UserId_BlockedTenantId_BlockedUserId",
                table: "chat_external_blocks");

            migrationBuilder.DropIndex(
                name: "IX_chat_conversations_TenantId_Key",
                table: "chat_conversations");

            // NCLOB back to NVARCHAR2 is refused in place too (ORA-22859): same way round, cut to the old length.
            migrationBuilder.Sql("ALTER TABLE \"chat_reports\" ADD (\"TextCopy_old\" NVARCHAR2(2000))");
            migrationBuilder.Sql("UPDATE \"chat_reports\" SET \"TextCopy_old\" = DBMS_LOB.SUBSTR(\"TextCopy\", 2000, 1)");
            migrationBuilder.Sql("ALTER TABLE \"chat_reports\" DROP COLUMN \"TextCopy\"");
            migrationBuilder.Sql("ALTER TABLE \"chat_reports\" RENAME COLUMN \"TextCopy_old\" TO \"TextCopy\"");

            migrationBuilder.AlterColumn<string>(
                name: "Status",
                table: "chat_reports",
                type: "NVARCHAR2(12)",
                maxLength: 12,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(12)",
                oldMaxLength: 12,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "SenderId",
                table: "chat_reports",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ResolutionNote",
                table: "chat_reports",
                type: "NVARCHAR2(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ReporterId",
                table: "chat_reports",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Reason",
                table: "chat_reports",
                type: "NVARCHAR2(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "PeerOutcome",
                table: "chat_reports",
                type: "NVARCHAR2(12)",
                maxLength: 12,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(12)",
                oldMaxLength: 12,
                oldNullable: true,
                oldDefaultValue: "");

            migrationBuilder.AlterColumn<string>(
                name: "Note",
                table: "chat_reports",
                type: "NVARCHAR2(900)",
                maxLength: 900,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(900)",
                oldMaxLength: 900,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "chat_profiles",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Handle",
                table: "chat_profiles",
                type: "NVARCHAR2(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(30)",
                oldMaxLength: 30,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "PairId",
                table: "chat_pair_call_records",
                type: "NVARCHAR2(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "chat_notices",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            // NCLOB back to NVARCHAR2 is refused in place too (ORA-22859): same way round, cut to the old length.
            migrationBuilder.Sql("ALTER TABLE \"chat_messages\" ADD (\"Text_old\" NVARCHAR2(2000))");
            migrationBuilder.Sql("UPDATE \"chat_messages\" SET \"Text_old\" = DBMS_LOB.SUBSTR(\"Text\", 2000, 1)");
            migrationBuilder.Sql("ALTER TABLE \"chat_messages\" DROP COLUMN \"Text\"");
            migrationBuilder.Sql("ALTER TABLE \"chat_messages\" RENAME COLUMN \"Text_old\" TO \"Text\"");

            migrationBuilder.AlterColumn<string>(
                name: "SenderId",
                table: "chat_messages",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "SearchText",
                table: "chat_messages",
                type: "NVARCHAR2(2000)",
                maxLength: 2000,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(2000)",
                oldMaxLength: 2000,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "MentionsCsv",
                table: "chat_messages",
                type: "NVARCHAR2(1500)",
                maxLength: 1500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(1500)",
                oldMaxLength: 1500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ExternalId",
                table: "chat_messages",
                type: "NVARCHAR2(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(40)",
                oldMaxLength: 40,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "AttachmentsJson",
                table: "chat_messages",
                type: "NCLOB",
                maxLength: 3000,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NCLOB",
                oldMaxLength: 3000,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "chat_members",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Target",
                table: "chat_holds",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Scope",
                table: "chat_holds",
                type: "NVARCHAR2(12)",
                maxLength: 12,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(12)",
                oldMaxLength: 12,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Reason",
                table: "chat_holds",
                type: "NVARCHAR2(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CreatedBy",
                table: "chat_holds",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "TenantsCsv",
                table: "chat_external_policy",
                type: "NVARCHAR2(1500)",
                maxLength: 1500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(1500)",
                oldMaxLength: 1500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "PairId",
                table: "chat_external_invitations",
                type: "NVARCHAR2(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(40)",
                oldMaxLength: 40,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "OtherUserId",
                table: "chat_external_invitations",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "OtherTenantId",
                table: "chat_external_invitations",
                type: "NVARCHAR2(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "OtherName",
                table: "chat_external_invitations",
                type: "NVARCHAR2(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(120)",
                oldMaxLength: 120,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Note",
                table: "chat_external_invitations",
                type: "NVARCHAR2(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "LocalUserId",
                table: "chat_external_invitations",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "chat_external_call_guests",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "PairId",
                table: "chat_external_call_guests",
                type: "NVARCHAR2(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(40)",
                oldMaxLength: 40,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "chat_external_call_guests",
                type: "NVARCHAR2(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "chat_external_blocks",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "BlockedUserId",
                table: "chat_external_blocks",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "BlockedTenantId",
                table: "chat_external_blocks",
                type: "NVARCHAR2(100)",
                maxLength: 100,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(100)",
                oldMaxLength: 100,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "chat_erase_requests",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "EnabledBy",
                table: "chat_encryption_settings",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Wrapped",
                table: "chat_data_keys",
                type: "NVARCHAR2(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "LastMessagePreview",
                table: "chat_conversations",
                type: "NVARCHAR2(600)",
                maxLength: 600,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(600)",
                oldMaxLength: 600,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Key",
                table: "chat_conversations",
                type: "NVARCHAR2(300)",
                maxLength: 300,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(300)",
                oldMaxLength: 300,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "CreatedBy",
                table: "chat_conversations",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Target",
                table: "chat_audit",
                type: "NVARCHAR2(200)",
                maxLength: 200,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(200)",
                oldMaxLength: 200,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Reason",
                table: "chat_audit",
                type: "NVARCHAR2(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ActorId",
                table: "chat_audit",
                type: "NVARCHAR2(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Action",
                table: "chat_audit",
                type: "NVARCHAR2(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "NVARCHAR2(40)",
                oldMaxLength: 40,
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_reports_TenantId_ReporterId_ConversationId_Seq",
                table: "chat_reports",
                columns: new[] { "TenantId", "ReporterId", "ConversationId", "Seq" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_profiles_TenantId_UserId",
                table: "chat_profiles",
                columns: new[] { "TenantId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_notices_TenantId_UserId_ConversationId",
                table: "chat_notices",
                columns: new[] { "TenantId", "UserId", "ConversationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_members_ConversationId_UserId",
                table: "chat_members",
                columns: new[] { "ConversationId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_invitations_TenantId_PairId_Direction",
                table: "chat_external_invitations",
                columns: new[] { "TenantId", "PairId", "Direction" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_external_blocks_TenantId_UserId_BlockedTenantId_BlockedUserId",
                table: "chat_external_blocks",
                columns: new[] { "TenantId", "UserId", "BlockedTenantId", "BlockedUserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_chat_conversations_TenantId_Key",
                table: "chat_conversations",
                columns: new[] { "TenantId", "Key" },
                unique: true);
        }
    }
}
