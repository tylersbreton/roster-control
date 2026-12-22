using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RosterControl.Data.Migrations
{
    /// <inheritdoc />
    public partial class GalleryCopies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CopiedContent",
                table: "Builds",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CopiedFromId",
                table: "Builds",
                type: "TEXT",
                maxLength: 16,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CopiedVersion",
                table: "Builds",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CopiedContent",
                table: "Builds");

            migrationBuilder.DropColumn(
                name: "CopiedFromId",
                table: "Builds");

            migrationBuilder.DropColumn(
                name: "CopiedVersion",
                table: "Builds");
        }
    }
}
