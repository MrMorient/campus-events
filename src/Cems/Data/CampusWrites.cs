using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Cems.Data;

public static class CampusWrites
{
    public static async Task<IDbContextTransaction> BeginWriteAsync(this CampusDb db)
    {
        // SQLite begins an immediate write transaction. SQL Server takes a database-scoped
        // application lock so competing requests also wait before reading availability.
        var transaction = await db.Database.BeginTransactionAsync();
        if (!db.Database.IsSqlServer())
            return transaction;

        try
        {
            await db.Database.ExecuteSqlRawAsync("""
                DECLARE @lockResult int;
                EXEC @lockResult = sys.sp_getapplock
                    @Resource = N'Cems.CampusWrites', @LockMode = 'Exclusive',
                    @LockOwner = 'Transaction', @LockTimeout = 10000;
                IF @lockResult < 0
                    THROW 51000, 'Unable to start a campus write transaction.', 1;
                """);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
