using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DentalPMS.Api.Infrastructure.Persistence;

internal static class SchedulingRevision
{
    public static Task LockAsync(PmsDbContext database, CancellationToken token)
        => database.Database.ExecuteSqlRawAsync("SELECT revision FROM scheduling_revision WHERE id = 1 FOR UPDATE", token);

    public static Task<long> ReadAsync(PmsDbContext database, CancellationToken token)
        => database.Database.SqlQuery<long>(
            $"""SELECT revision AS "Value" FROM scheduling_revision WHERE id = {1}""").SingleAsync(token);

    public static async Task<IDbContextTransaction> BeginSchedulingWriteAsync(
        this PmsDbContext database, CancellationToken token)
    {
        var transaction = await database.Database.BeginTransactionAsync(token);
        try
        {
            await LockAsync(database, token);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}
