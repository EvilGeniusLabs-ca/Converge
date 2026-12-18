using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Converge.Data.Migrations
{
    /// <inheritdoc />
    public partial class ClipboardSwitch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "SyncClipboard",
                table: "Connections",
                type: "INTEGER",
                nullable: false,
                // Existing connections share the clipboard, as new ones do
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SyncClipboard",
                table: "Connections");
        }
    }
}
