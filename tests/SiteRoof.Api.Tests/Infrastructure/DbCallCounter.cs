using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace SiteRoof.Api.Tests.Infrastructure;

/// <summary>
/// Counts every database connection EF Core opens. Each query, command, migration and health check opens a
/// connection, so an unchanged count over a period means the app made no database calls during it.
/// </summary>
public sealed class DbCallCounter : DbConnectionInterceptor
{
    private int _opens;

    public int Opens => Volatile.Read(ref _opens);

    public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
    {
        Interlocked.Increment(ref _opens);
        return result;
    }

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
        InterceptionResult result, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _opens);
        return ValueTask.FromResult(result);
    }
}
