using Microsoft.EntityFrameworkCore;

namespace Converge.Data
{
    // Hands out one short-lived context per operation, opened with the database
    // file's current password. The password is only known after the user unlocks,
    // and changes with the master password, so options are built from the file each
    // time rather than once at startup.
    public sealed class ConvergeDbContextFactory : IDbContextFactory<ConvergeDbContext>
    {
        private readonly DatabaseFile _file;

        public ConvergeDbContextFactory(DatabaseFile file) => _file = file;

        public ConvergeDbContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<ConvergeDbContext>().UseSqlite(_file.ConnectionString).Options);
    }
}
