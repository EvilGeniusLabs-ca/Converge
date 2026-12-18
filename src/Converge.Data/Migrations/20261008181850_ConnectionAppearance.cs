using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Converge.Data.Migrations
{
    /// <inheritdoc />
    public partial class ConnectionAppearance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ColourDepth",
                table: "Connections",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DesktopHeight",
                table: "Connections",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DesktopWidth",
                table: "Connections",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "GraphicsPipeline",
                table: "Connections",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PictureQuality",
                table: "Connections",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Scale",
                table: "Connections",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TerminalFont",
                table: "Connections",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "TerminalFontSize",
                table: "Connections",
                type: "REAL",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ColourDepth",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "DesktopHeight",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "DesktopWidth",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "GraphicsPipeline",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "PictureQuality",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "Scale",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "TerminalFont",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "TerminalFontSize",
                table: "Connections");
        }
    }
}
