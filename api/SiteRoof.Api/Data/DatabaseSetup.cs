using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using SiteRoof.Api.Domain;

namespace SiteRoof.Api.Data;

/// <summary>
/// SQL Server / Azure SQL connection settings and the startup initialization (migrations + base roles).
/// A serverless Azure SQL database auto-pauses when idle and takes up to about a minute to resume, so the
/// connection timeout and the retry policy are sized for that.
/// </summary>
public static class DatabaseSetup
{
    /// <summary>Minimum connect timeout: a paused serverless database can take this long to accept logins.</summary>
    public const int MinConnectTimeoutSeconds = 60;

    public const int MaxRetryCount = 6;
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(20);
    public const int CommandTimeoutSeconds = 30;

    /// <summary>Applying migrations to an empty, just-resumed database can take longer than a normal query.</summary>
    public static readonly TimeSpan MigrationCommandTimeout = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Raises the connect timeout to at least <see cref="MinConnectTimeoutSeconds"/> and, when <paramref name="requireEncryption"/>
    /// is set, refuses a connection string that turns encryption off.
    /// </summary>
    public static string PrepareConnectionString(string connectionString, bool requireEncryption)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        if (builder.ConnectTimeout < MinConnectTimeoutSeconds) builder.ConnectTimeout = MinConnectTimeoutSeconds;
        if (requireEncryption && builder.Encrypt == SqlConnectionEncryptOption.Optional)
        {
            throw new InvalidOperationException("ConnectionStrings:SiteRoof must use Encrypt=True outside Development.");
        }
        return builder.ConnectionString;
    }

    /// <summary>SQL Server options shared by the app: transient-fault retries (including a resuming database) and timeouts.</summary>
    public static void Configure(SqlServerDbContextOptionsBuilder sql)
    {
        sql.EnableRetryOnFailure(maxRetryCount: MaxRetryCount, maxRetryDelay: MaxRetryDelay, errorNumbersToAdd: null);
        sql.CommandTimeout(CommandTimeoutSeconds);
    }

    /// <summary>
    /// Applies pending migrations (creating the schema and views in an empty database) and ensures the base roles
    /// exist. Safe to run on every start and from several instances: EF Core serializes migrations with a database
    /// lock, already-applied migrations are skipped, and roles are only created when missing.
    /// </summary>
    public static async Task InitializeAsync(IServiceProvider services, CancellationToken ct = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SiteRoofDbContext>();
        db.Database.SetCommandTimeout(MigrationCommandTimeout);
        await db.Database.MigrateAsync(ct);

        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var role in TenantRoles.All)
        {
            if (await roles.RoleExistsAsync(role)) continue;
            IdentityResult created;
            try
            {
                created = await roles.CreateAsync(new IdentityRole<Guid>(role));
            }
            catch (DbUpdateException)
            {
                // Another instance created it between the check and the insert (unique role name).
                db.ChangeTracker.Clear();
                if (await roles.RoleExistsAsync(role)) continue;
                throw;
            }
            if (!created.Succeeded)
            {
                throw new InvalidOperationException($"Could not create role {role}: " + string.Join("; ", created.Errors.Select(e => e.Description)));
            }
        }
    }
}
