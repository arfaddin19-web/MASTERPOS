using MasterPOS.Api.Printing;
using MasterPOS.Tests.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MasterPOS.Tests;

/// <summary>
/// The print-dispatch mode fork (SAAS-ROADMAP §4's print row + Phase 1
/// background-service work): the in-process print drainer is an ONPREM
/// component only. Cloud mode is ENQUEUE-ONLY until the Phase 3 local print
/// agent exists — the cloud server has no printers (and RawPrinter is
/// winspool P/Invoke, Windows-only), so draining there would mark every
/// tenant's slip Failed against a box that cannot print. OnPrem keeps the
/// proven lane design byte-for-byte.
///
/// These tests pin the REGISTRATION fork itself — the thing a future edit
/// would most plausibly silently undo (an unconditional AddHostedService
/// reads innocuously and would only fail in production Cloud mode). They
/// assert DI composition, not drain behaviour: a behavioural "job stays
/// Pending" test would have to seed a Pending row into the SHARED test
/// database, where the fixture's OnPrem drainer is live and would try to
/// print it to a real printer on this machine (the exact hazard
/// PrintQueueTenancyTests documents by using Status=Success).
///
/// Both tests boot their OWN host via <see cref="ApiTestFixture.CreateModeHost"/>
/// rather than asserting on the fixture: the fixture's mode follows the CI
/// leg's DEPLOYMENT__MODE, so "the fixture is OnPrem" is only true on the
/// OnPrem leg.
///
/// The retention sweep is asserted in BOTH modes on purpose: it is a global
/// age-based housekeeping DELETE with no printer dependency, so it must keep
/// running on a Cloud host too.
/// </summary>
[Collection(ApiCollection.Name)]
public class PrintDispatchModeTests
{
    private readonly ApiTestFixture _fixture;

    public PrintDispatchModeTests(ApiTestFixture fixture) => _fixture = fixture;

    [Fact]
    public void OnPrem_mode_registers_the_local_print_drainer()
    {
        using var host = _fixture.CreateModeHost("OnPrem");

        var hosted = host.Services.GetServices<IHostedService>();

        Assert.Contains(hosted, s => s is BackgroundPrintService);
        Assert.Contains(hosted, s => s is PrintJobRetentionService);
    }

    [Fact]
    public void Cloud_mode_never_registers_the_local_print_drainer()
    {
        using var host = _fixture.CreateModeHost("Cloud");

        var hosted = host.Services.GetServices<IHostedService>();

        // The whole point: no component in a Cloud process may attempt
        // winspool delivery — slips wait for the Phase 3 agent instead.
        Assert.DoesNotContain(hosted, s => s is BackgroundPrintService);
        // ...but housekeeping still runs: it never touches a printer.
        Assert.Contains(hosted, s => s is PrintJobRetentionService);
    }
}
