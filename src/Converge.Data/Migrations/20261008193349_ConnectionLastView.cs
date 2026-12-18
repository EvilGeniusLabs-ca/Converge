using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Converge.Data.Migrations
{
    /// <inheritdoc />
    public partial class ConnectionLastView : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LastView",
                table: "Connections",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WindowHeight",
                table: "Connections",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WindowWidth",
                table: "Connections",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WindowX",
                table: "Connections",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "WindowY",
                table: "Connections",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastView",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "WindowHeight",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "WindowWidth",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "WindowX",
                table: "Connections");

            migrationBuilder.DropColumn(
                name: "WindowY",
                table: "Connections");
        }
    }
}
