using System.Net;
using System.Net.Http.Json;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// The uptime probe (SAAS-ROADMAP Phase 2: "uptime probe on /api/health").
/// Three contracts:
///
///  1. anonymous — a probe has no credential, and the endpoint is exempted
///     from the license gate in Program.cs so "locked" and "down" stay
///     separately alertable (a blocked site must not page as dead);
///  2. it reports the mode Program.cs forked on — the same key the login
///     form reads, so the two can never disagree;
///  3. it tells the truth about the DATABASE: an unreachable server must
///     yield 503, not a cheerful 200 from a process that can no longer
///     serve anyone (the failure an uptime probe exists to catch).
/// </summary>
[Collection(ApiCollection.Name)]
public class HealthEndpointTests
{
    private readonly ApiTestFixture _fixture;

    public HealthEndpointTests(ApiTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task OnPrem_host_reports_healthy_with_its_mode()
    {
        using var host = _fixture.CreateModeHost("OnPrem");
        var anonymous = host.CreateClient(); // no Authorization header

        var response = await anonymous.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(body);
        Assert.Equal("ok", body!.Status);
        Assert.Equal("ok", body.Database);
        Assert.Equal("OnPrem", body.Mode);
        Assert.False(string.IsNullOrWhiteSpace(body.Version));
    }

    [Fact]
    public async Task Cloud_host_reports_Cloud_mode()
    {
        using var host = _fixture.CreateModeHost("Cloud");
        var anonymous = host.CreateClient();

        var response = await anonymous.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(body);
        Assert.Equal("ok", body!.Status);
        Assert.Equal("Cloud", body.Mode);
    }

    [Fact]
    public async Task Unreachable_database_reports_service_unavailable_not_ok()
    {
        // Port 1 refuses instantly, so the probe fails fast instead of
        // waiting out the 15s default login timeout. The host still boots:
        // Cloud registers no print drainer (Phase 1 mode gate) and nothing
        // else touches SQL at startup — which is exactly why the PROBE must
        // check the database itself.
        using var host = _fixture.CreateModeHost("Cloud",
            "Server=127.0.0.1,1;Connect Timeout=2;Database=MasterPOS_HealthProbe;" +
            "Integrated Security=True;TrustServerCertificate=True");
        var anonymous = host.CreateClient();

        var response = await anonymous.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(body);
        Assert.Equal("unavailable", body!.Status);
        Assert.Equal("down", body.Database);
    }

    private sealed record HealthResponse(string Status, string Database, string Mode, string Version);
}
