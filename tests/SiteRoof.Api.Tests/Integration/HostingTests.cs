using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using SiteRoof.Api.Data;
using SiteRoof.Api.Domain;
using SiteRoof.Api.Features.Demo;
using SiteRoof.Api.Features.Integrations;
using SiteRoof.Api.Tests.Infrastructure;

namespace SiteRoof.Api.Tests.Integration;

/// <summary>
/// Free-tier hosting behaviour: a serverless database auto-pauses only if the app stops querying it, so an idle
/// app must make no database calls; startup must initialize an empty database and be safe to repeat.
/// Each test runs its own copy of the app against its own database on the shared SQL Server container.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class HostingTests(SiteRoofFactory factory)
{
    [Fact]
    public void The_outbox_dispatcher_is_the_only_hosted_service_the_app_registers()
    {
        var ours = factory.Services.GetServices<IHostedService>()
            .Where(s => s.GetType().Assembly == typeof(Program).Assembly)
            .Select(s => s.GetType())
            .ToList();
        Assert.Equal(new[] { typeof(OutboxDispatcher) }, ours);
    }

    [Fact]
    public async Task Startup_initializes_an_empty_database_and_is_safe_to_repeat()
    {
        const string database = "SiteRoofStartup";
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using (var first = factory.CreateIsolatedApp(database, clock))
        {
            first.CreateClient();
        }

        await using var second = factory.CreateIsolatedApp(database, clock);
        second.CreateClient();
        await DatabaseSetup.InitializeAsync(second.Services);

        await using var scope = second.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SiteRoofDbContext>();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(db.Database.GetMigrations().Count(), (await db.Database.GetAppliedMigrationsAsync()).Count());
        var roles = await db.Roles.Select(r => r.Name!).ToListAsync();
        Assert.Equal(TenantRoles.All.Order(), roles.Order());
        var views = await db.Database.SqlQuery<string>($"SELECT name AS [Value] FROM sys.views").ToListAsync();
        Assert.Contains("vw_ProjectWorkOrderRollup", views);
        Assert.Contains("vw_WorkPackageCompletion", views);
    }

    [Fact]
    public async Task An_idle_app_makes_no_database_calls_and_committed_approvals_wake_the_dispatcher()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var counter = new DbCallCounter();
        await using var app = factory.CreateIsolatedApp("SiteRoofIdle", clock, builder =>
        {
            builder.UseSetting("Outbox:DispatcherEnabled", "true");
            builder.UseSetting("Demo:CleanupOnDemoStart", "true");
            builder.ConfigureTestServices(s => s.ConfigureDbContext<SiteRoofDbContext>(o => o.AddInterceptors(counter)));
        });
        var heartbeat = app.Services.GetRequiredService<WorkerHeartbeat>();
        var cleanup = app.Services.GetRequiredService<DemoCleanup>();
        var http = app.CreateClient();

        // 1. Startup: migrations plus one dispatcher pass over the empty outbox, then it waits for a signal.
        await WaitUntilAsync(() => Task.FromResult(heartbeat.State == DispatcherState.Idle), "dispatcher idle after startup");
        await AssertNoDatabaseCallsWhileIdleAsync(clock, counter, heartbeat);

        // 2. Liveness (Render's health check) never touches the database; readiness does.
        var before = counter.Opens;
        for (var i = 0; i < 3; i++) Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/live")).StatusCode);
        Assert.Equal(before, counter.Opens);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/health/ready")).StatusCode);
        Assert.True(counter.Opens > before, "readiness should query the database");

        // 3. Starting a demo runs cleanup once and signals the dispatcher, which schedules the seeded ERP retry (due in 75 s).
        var client = new TestApiClient(app);
        await client.StartDemoAsync("manager");
        var firstCleanup = Assert.IsAssignableFrom<Task>(cleanup.Current);
        await firstCleanup;
        // Within the interval another demo start does not run cleanup again.
        await new TestApiClient(app).StartDemoAsync("crew");
        Assert.Same(firstCleanup, cleanup.Current);
        await WaitUntilAsync(() => Task.FromResult(heartbeat.State == DispatcherState.Scheduled), "dispatcher scheduled for the seeded retry");

        // 4. An approval commits an outbox row; the signal delivers it immediately (the mock ERP answers 503 the first time).
        var list = await client.GetJsonAsync("/api/material-requests?status=Submitted&pageSize=100");
        var requestId = list.GetProperty("items").EnumerateArray()
            .First(m => m.GetProperty("workOrderKey").GetString() == "RBL-007").GetProperty("id").GetGuid();
        await client.PostJsonAsync($"/api/material-requests/{requestId}/decision", new { decision = "Approve" });
        await WaitUntilAsync(async () => (await OutboxForAsync(app, requestId)).Attempts == 1, "first attempt right after the approval");
        var first = await OutboxForAsync(app, requestId);
        Assert.Equal(OutboxStatus.Pending, first.Status);
        Assert.StartsWith("503", first.LastError);

        // 5. While work is pending, the dispatcher wakes for the retry on its own once the backoff has passed.
        clock.Advance(TimeSpan.FromSeconds(30));
        await WaitUntilAsync(async () => (await OutboxForAsync(app, requestId)).Status == OutboxStatus.Succeeded, "retry after backoff");

        // 6. The seeded retry is delivered too; with an empty queue the dispatcher idles and the database is left alone.
        clock.Advance(TimeSpan.FromMinutes(2));
        await WaitUntilAsync(async () => !await AnyOutstandingAsync(app), "seeded retry delivered");
        await WaitUntilAsync(() => Task.FromResult(heartbeat.State == DispatcherState.Idle), "dispatcher idle after the queue drained");
        await AssertNoDatabaseCallsWhileIdleAsync(clock, counter, heartbeat);

        // 7. The idle hours above passed the cleanup interval, so the next demo start runs cleanup again.
        await new TestApiClient(app).StartDemoAsync("crew");
        Assert.NotSame(firstCleanup, cleanup.Current);
        await cleanup.Current!;
    }

    /// <summary>Six idle hours on the app's clock (firing any timers registered with it), plus real time for anything else.</summary>
    private static async Task AssertNoDatabaseCallsWhileIdleAsync(FakeTimeProvider clock, DbCallCounter counter, WorkerHeartbeat heartbeat)
    {
        var before = counter.Opens;
        for (var i = 0; i < 24; i++)
        {
            clock.Advance(TimeSpan.FromMinutes(15));
            await Task.Delay(50);
        }
        await Task.Delay(TimeSpan.FromSeconds(1));
        Assert.Equal(DispatcherState.Idle, heartbeat.State);
        Assert.Equal(before, counter.Opens);
    }

    private static async Task<IntegrationOutbox> OutboxForAsync(WebApplicationFactory<Program> app, Guid requestId)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SiteRoofDbContext>();
        return await db.IntegrationOutbox.All().AsNoTracking().SingleAsync(o => o.AggregateId == requestId);
    }

    private static async Task<bool> AnyOutstandingAsync(WebApplicationFactory<Program> app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SiteRoofDbContext>();
        return await db.IntegrationOutbox.All().AnyAsync(o => o.Status == OutboxStatus.Pending || o.Status == OutboxStatus.Processing);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string what, int seconds = 30)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Timed out waiting for: {what}");
            await Task.Delay(100);
        }
    }
}
