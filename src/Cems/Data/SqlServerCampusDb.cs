using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Cems.Data;

public sealed class SqlServerCampusDb(DbContextOptions<SqlServerCampusDb> options)
    : CampusDb(options), IDataProtectionKeyContext
{
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
}

public sealed class SqlServerCampusDbFactory : IDesignTimeDbContextFactory<SqlServerCampusDb>
{
    public SqlServerCampusDb CreateDbContext(string[] args)
    {
        // Scaffolding and SQL script generation work without a reachable database.
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__CampusSqlServer")
            ?? "Server=localhost;Database=Cems;Integrated Security=True";
        var options = new DbContextOptionsBuilder<SqlServerCampusDb>().UseSqlServer(connection).Options;
        return new SqlServerCampusDb(options);
    }
}
