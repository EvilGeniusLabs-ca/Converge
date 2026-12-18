using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Converge.Data.Migrations
{
    /// <inheritdoc />
    public partial class EncryptedSecrets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "KeyPassphrase",
                table: "Connections",
                type: "TEXT",
                nullable: true);

            // Encryption moved to AES-GCM and secrets are now actually encrypted.
            // Existing data was test data only (decided 2026-09-29), so it is reset
            // rather than converted: the old vault is removed, which makes the next
            // start ask for a new master password, and saved passwords are cleared -
            // they were plain text. Key passphrases were stored in Notes; Notes is
            // left alone because it may also hold real notes.
            migrationBuilder.Sql("DELETE FROM SiteSettings WHERE Key IN ('EncryptionSalt', 'EncryptionCheck');");
            migrationBuilder.Sql("UPDATE Connections SET Password = NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "KeyPassphrase",
                table: "Connections");
        }
    }
}
