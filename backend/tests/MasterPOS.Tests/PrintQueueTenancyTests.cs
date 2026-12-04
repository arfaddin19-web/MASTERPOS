using MasterPOS.Application.Common;
using MasterPOS.Application.Printing;
using MasterPOS.Domain.Printing;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Claims;

namespace MasterPOS.Tests;

/// <summary>
/// Tenancy of the print queue (SAAS-ROADMAP Phase 1, entity sweep).
///
/// PendingPrintJob is a ROOT table — nothing points at it — so it cannot
/// borrow a CompanyId from a parent and had to gain its own. These tests pin
/// the two halves of that fix:
///
///   1. the ONLY write path (EnqueueAsync) stamps the caller's company, so a
///      client can neither omit nor choose the owner;
///   2. resolving the service OUTSIDE a request (exactly what the background
///      drainer and retention sweep do) never reads the request-bound user
///      context, because ICurrentUserContext throws without an HTTP context —
///      the queue must stay usable from a background scope.
///
/// CAREFUL: the fixture boots the REAL BackgroundPrintService, which polls
/// every 300ms and would send a Pending job to a PHYSICAL printer on this
/// machine. Every job created here is Status=Success (the drainer only fetches
/// Pending) and is deleted again at the end of the test.
/// </summary>
[Collection(ApiCollection.Name)]
public class PrintQueueTenancyTests : IDisposable
{
    private const string TestPrinter = "Tenancy Test Printer";

    private readonly ApiTestFixture _fixture;

    public PrintQueueTenancyTests(ApiTestFixture fixture) => _fixture = fixture;

    /// <summary>Per-test cleanup (xUnit constructs the class fresh for every
    /// [Fact] and disposes it after): removes anything this test enqueued so
    /// rows never leak into another test's assertions or into a later run's
    /// state-dependent expectations. Deleting by our own sentinel printer name
    /// means we can only ever remove our own rows.</summary>
    public void Dispose()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        db.PrintJobs.Where(j => j.Printer == TestPrinter).ExecuteDelete();
    }

    private static PendingPrintJob Job(PrintJobStatus status = PrintJobStatus.Success) => new()
    {
        Printer = TestPrinter,
        DocName = "tenancy-test",
        Text = "TENANCY TEST SLIP",
        Status = status,
    };

    private static void SignInAs(IServiceProvider services, Guid companyId)
    {
        // The production ICurrentUserContext reads the JWT off HttpContext —
        // replicate exactly that shape so the test exercises the real
        // HttpCurrentUserContext, not a stub that could diverge from it.
        var accessor = services.GetRequiredService<IHttpContextAccessor>();
        var identity = new ClaimsIdentity(
            new[]
            {
                new Claim("companyId", companyId.ToString()),
                new Claim(ClaimTypes.Name, "test-admin"),
            },
            authenticationType: "TestAuth");
        accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) };
    }

    [Fact]
    public async Task Enqueue_stamps_the_callers_company_onto_the_job()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        SignInAs(scope.ServiceProvider, _fixture.CompanyId);

        var queue = scope.ServiceProvider.GetRequiredService<IPrintJobService>();
        var job = Job();
        await queue.EnqueueAsync(job);

        Assert.Equal(_fixture.CompanyId, job.CompanyId);

        // And it is what actually landed in SQL, not just the in-memory entity.
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var stored = await db.PrintJobs.AsNoTracking().SingleAsync(j => j.Id == job.Id);
        Assert.Equal(_fixture.CompanyId, stored.CompanyId);
    }

    [Fact]
    public async Task A_client_cannot_choose_or_blank_the_owner_company()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        SignInAs(scope.ServiceProvider, _fixture.CompanyId);

        var queue = scope.ServiceProvider.GetRequiredService<IPrintJobService>();

        // A hostile/buggy payload trying to claim another company is
        // overwritten — the owner comes from the JWT, never the payload.
        var spoofed = Job();
        spoofed.CompanyId = Guid.NewGuid();
        await queue.EnqueueAsync(spoofed);
        Assert.Equal(_fixture.CompanyId, spoofed.CompanyId);

        // A caller with NO company claim cannot enqueue at all: rather than
        // write a Guid.Empty owner (which no tenant filter would ever match,
        // making the slip permanently invisible), it fails loudly.
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity()), // authenticated-looking, no companyId
        };
        var claimless = Job();
        await Assert.ThrowsAsync<AppException>(() => queue.EnqueueAsync(claimless));
    }

    [Fact]
    public async Task The_queue_stays_usable_from_a_background_scope()
    {
        using var scope = _fixture.Factory.Services.CreateScope();

        // No HttpContext at all — the exact shape of BackgroundPrintService and
        // PrintJobRetentionService scopes. The read/maintenance paths must work
        // without one; only EnqueueAsync (which stamps an owner) is
        // request-bound by design.
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = null;

        var queue = scope.ServiceProvider.GetRequiredService<IPrintJobService>();

        var batch = await queue.FetchBatchAsync(1);                    // drainer's poll
        Assert.NotNull(batch);

        var purged = await queue.PurgeCompletedAsync(DateTime.UtcNow.AddDays(-1)); // retention sweep
        Assert.True(purged >= 0);

        await queue.ResetInFlightAsync();                              // startup re-queue
    }
}
