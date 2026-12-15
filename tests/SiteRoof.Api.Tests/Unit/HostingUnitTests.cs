using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Time.Testing;
using SiteRoof.Api.Data;
using SiteRoof.Api.Features.Integrations;

namespace SiteRoof.Api.Tests.Unit;

public sealed class HostingUnitTests
{
    private const string Azure =
        "Server=tcp:example.database.windows.net,1433;Initial Catalog=siteroof;User ID=app;Password=placeholder;Encrypt=True;TrustServerCertificate=False;";

    [Fact]
    public void Connection_timeout_is_raised_to_cover_a_resuming_serverless_database()
    {
        var prepared = new SqlConnectionStringBuilder(DatabaseSetup.PrepareConnectionString(Azure, requireEncryption: true));
        Assert.Equal(DatabaseSetup.MinConnectTimeoutSeconds, prepared.ConnectTimeout);
        Assert.Equal(SqlConnectionEncryptOption.Mandatory, prepared.Encrypt);
        Assert.False(prepared.TrustServerCertificate);
    }

    [Fact]
    public void A_longer_connection_timeout_is_kept()
    {
        var prepared = new SqlConnectionStringBuilder(DatabaseSetup.PrepareConnectionString(Azure + "Connection Timeout=90;", requireEncryption: true));
        Assert.Equal(90, prepared.ConnectTimeout);
    }

    [Fact]
    public void Unencrypted_connections_are_refused_when_encryption_is_required()
    {
        var plain = Azure.Replace("Encrypt=True", "Encrypt=False");
        Assert.Throws<InvalidOperationException>(() => DatabaseSetup.PrepareConnectionString(plain, requireEncryption: true));
        Assert.NotNull(DatabaseSetup.PrepareConnectionString(plain, requireEncryption: false));
    }

    [Fact]
    public async Task Outbox_signals_coalesce_and_waits_time_out_on_the_given_clock()
    {
        var clock = new FakeTimeProvider();
        var signal = new OutboxSignal();

        signal.Notify();
        signal.Notify();
        Assert.True(await signal.WaitAsync(TimeSpan.FromMinutes(5), clock, CancellationToken.None));

        // The second Notify coalesced into the first: the next wait only ends when the clock passes the timeout.
        var wait = signal.WaitAsync(TimeSpan.FromMinutes(5), clock, CancellationToken.None);
        Assert.False(wait.IsCompleted);
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.False(await wait);

        // A wait without a timeout ends only on a signal.
        var untilSignal = signal.WaitAsync(null, clock, CancellationToken.None);
        clock.Advance(TimeSpan.FromDays(1));
        Assert.False(untilSignal.IsCompleted);
        signal.Notify();
        Assert.True(await untilSignal);
    }
}
