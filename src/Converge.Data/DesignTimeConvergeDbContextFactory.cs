using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Converge.Data
{
    public class DesignTimeConvergeDbContextFactory : IDesignTimeDbContextFactory<ConvergeDbContext>
    {
        public ConvergeDbContext CreateDbContext(string[] args)
        {
            var optionsBuilder = new DbContextOptionsBuilder<ConvergeDbContext>();
            // No password: enough for adding migrations, which never open the file.
            optionsBuilder.UseSqlite(new DatabaseFile(DatabaseLocation.Path).ConnectionString);

            return new ConvergeDbContext(optionsBuilder.Options);
        }
    }
}
