using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Converge.Data.Migrations
{
    /// <inheritdoc />
    public partial class RdpFixedDesktop : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "RdpFixedDesktop",
                table: "Connections",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RdpFixedDesktop",
                table: "Connections");
        }
    }
}
