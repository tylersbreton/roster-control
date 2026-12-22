using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RosterControl.Data.Migrations
{
    /// <inheritdoc />
    public partial class SyncIds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "TierLists",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "Rosters",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "RosterGroups",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "RosterEntries",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "Matchups",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "SyncId",
                table: "Builds",
                type: "TEXT",
                maxLength: 32,
                nullable: false,
                defaultValue: "");

            // Every existing row gets its own random id (32 hex characters, like SyncIds.New()).
            foreach (var table in new[] { "Rosters", "RosterGroups", "RosterEntries", "Matchups", "Builds", "TierLists" })
                migrationBuilder.Sql($"UPDATE \"{table}\" SET \"SyncId\" = lower(hex(randomblob(16))) WHERE \"SyncId\" = '';");

            migrationBuilder.CreateIndex(
                name: "IX_TierLists_SyncId",
                table: "TierLists",
                column: "SyncId");

            migrationBuilder.CreateIndex(
                name: "IX_Rosters_SyncId",
                table: "Rosters",
                column: "SyncId");

            migrationBuilder.CreateIndex(
                name: "IX_RosterGroups_SyncId",
                table: "RosterGroups",
                column: "SyncId");

            migrationBuilder.CreateIndex(
                name: "IX_RosterEntries_SyncId",
                table: "RosterEntries",
                column: "SyncId");

            migrationBuilder.CreateIndex(
                name: "IX_Matchups_SyncId",
                table: "Matchups",
                column: "SyncId");

            migrationBuilder.CreateIndex(
                name: "IX_Builds_SyncId",
                table: "Builds",
                column: "SyncId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TierLists_SyncId",
                table: "TierLists");

            migrationBuilder.DropIndex(
                name: "IX_Rosters_SyncId",
                table: "Rosters");

            migrationBuilder.DropIndex(
                name: "IX_RosterGroups_SyncId",
                table: "RosterGroups");

            migrationBuilder.DropIndex(
                name: "IX_RosterEntries_SyncId",
                table: "RosterEntries");

            migrationBuilder.DropIndex(
                name: "IX_Matchups_SyncId",
                table: "Matchups");

            migrationBuilder.DropIndex(
                name: "IX_Builds_SyncId",
                table: "Builds");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "TierLists");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "Rosters");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "RosterGroups");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "RosterEntries");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "Matchups");

            migrationBuilder.DropColumn(
                name: "SyncId",
                table: "Builds");
        }
    }
}
