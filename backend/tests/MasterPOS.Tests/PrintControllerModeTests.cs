using System.Net;
using System.Net.Http.Json;
using MasterPOS.Api.Printing;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MasterPOS.Tests;

/// <summary>
/// The print-dispatch strategy fork at the ENQUEUE edge (SAAS-ROADMAP §4.2
/// rule 2 + Phase 2's "cloud API must be verified print-free and
/// OS-agnostic"): OnPrem validates against this machine's installed printers,
/// Cloud stores the request for the Phase 3 shop-side agent.
///
/// The Cloud assertions are deliberately OS-agnostic — that is the point.
/// A Cloud enqueue with a printer name that does NOT exist anywhere proves
/// Resolve was skipped on any OS: OnPrem would 400 (not installed) on
/// Windows and 500 (DllNotFoundException) on Linux, so a 200 means no
/// Win32 ran. Same for the printers endpoint: a real machine would return
/// installed printers on Windows and throw on Linux — an empty list proves
/// nothing was enumerated. That is what lets these tests run on the ubuntu
/// CI legs, where any OnPrem Win32 path would fail (no such test exists:
/// OnPrem printer validation stays covered by the DI-wiring assertion below,
/// which needs no printer).
///
/// The enqueued row lands in the SHARED test database, where the fixture's
/// OnPrem drainer is live: it may pick the job up and fail it against the
/// bogus printer name — harmless (no printer by that name exists, so no
/// paper can print), and Dispose deletes this run's row whatever state it
/// ends in.
/// </summary>
[Collection(ApiCollection.Name)]
public class PrintControllerModeTests : IDisposable
{
    private readonly ApiTestFixture _fixture;
    private readonly string _slipText;

    public PrintControllerModeTests(ApiTestFixture fixture)
    {
        _fixture = fixture;
        _slipText = $"ZZ print-mode {Guid.NewGuid():N}";
    }

    [Fact]
    public async Task Cloud_enqueue_stores_the_requested_printer_without_touching_Win32()
    {
        using var host = _fixture.CreateModeHost("Cloud");
        var client = AuthedClient(host);

        var response = await client.PostJsonAsync("/api/print", new
        {
            // A name that exists on no machine: OnPrem's Resolve would reject
            // it (400 on Windows, 500 on Linux) — so 200 proves Cloud never
            // resolved it locally.
            printer = "ZZ-Not-Installed-Printer",
            text = _slipText,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<EnqueueResponse>();
        Assert.NotNull(body);
        Assert.True(body!.Queued);
        Assert.Equal("ZZ-Not-Installed-Printer", body.Printer);
    }

    [Fact]
    public async Task Cloud_printers_endpoint_reports_no_local_printers()
    {
        using var host = _fixture.CreateModeHost("Cloud");
        var client = AuthedClient(host);

        var body = await client.GetFromJsonAsync<PrintersResponse>("/api/print/printers");

        Assert.NotNull(body);
        // Empty = Default()/List() never ran: a real machine would report its
        // Windows default and installed printers (Windows) or throw (Linux).
        Assert.Null(body!.DefaultPrinter);
        Assert.Empty(body.Printers);
    }

    [Fact]
    public void OnPrem_host_wires_the_Local_print_dispatcher()
    {
        using var host = _fixture.CreateModeHost("OnPrem");

        var dispatchers = host.Services.GetServices<IPrintDispatcher>();

        Assert.Contains(dispatchers, d => d is LocalPrintDispatcher);
        Assert.DoesNotContain(dispatchers, d => d is CloudEnqueueDispatcher);
    }

    [Fact]
    public void Cloud_host_wires_the_Cloud_enqueue_dispatcher()
    {
        using var host = _fixture.CreateModeHost("Cloud");

        var dispatchers = host.Services.GetServices<IPrintDispatcher>();

        Assert.Contains(dispatchers, d => d is CloudEnqueueDispatcher);
        Assert.DoesNotContain(dispatchers, d => d is LocalPrintDispatcher);
    }

    /// <summary>Authenticated client on a mode-pinned host: PrintController is
    /// [Authorize], and tokens minted by the fixture validate on any host
    /// (same Jwt:SigningKey from appsettings.json).</summary>
    private HttpClient AuthedClient(WebApplicationFactory<Program> host)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            _fixture.AdminClient.DefaultRequestHeaders.Authorization;
        return client;
    }

    public void Dispose()
    {
        // This run's enqueued slip only — matched on the unique text, so a
        // concurrent run's rows (none; the collection is serialized) and the
        // fixture's own history are untouched.
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        db.Database.ExecuteSqlInterpolated(
            $"DELETE FROM PrintJobs WHERE Text = {_slipText}");
    }

    private sealed record EnqueueResponse(bool Queued, string Printer);

    private sealed record PrintersResponse(string? DefaultPrinter, string[] Printers);
}
