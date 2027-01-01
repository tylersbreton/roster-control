using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RosterControl.Data.Migrations
{
    /// <inheritdoc />
    public partial class CounterPlan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CounterAnswers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SyncId = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Role = table.Column<int>(type: "INTEGER", nullable: false),
                    EnemyId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ChampionId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CounterAnswers", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CounterAnswers_Role_EnemyId_ChampionId",
                table: "CounterAnswers",
                columns: new[] { "Role", "EnemyId", "ChampionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CounterAnswers_SyncId",
                table: "CounterAnswers",
                column: "SyncId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CounterAnswers");
        }
    }
}
