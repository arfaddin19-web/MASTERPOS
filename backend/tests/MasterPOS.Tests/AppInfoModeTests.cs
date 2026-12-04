using System.Net.Http.Json;
using MasterPOS.Tests.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>
/// The login form's mode contract (SAAS-ROADMAP Phase 1): the SPA reads
/// `GET /api/app-info/version` BEFORE any token exists to decide whether to
/// render the organisation-code field (Cloud) or the classic two-field form
/// (OnPrem). Three properties are pinned here:
///
///  1. the endpoint reports the mode the host was CONFIGURED with — the same
///     `Deployment:Mode` key Program.cs forks on, not a copy that could drift;
///  2. it stays ANONYMOUS — it is called from the login screen, where no
///     credential exists yet, so an [Authorize] regression here would leave
///     the form permanently stuck on OnPrem rendering;
///  3. the fixture itself inherits `DEPLOYMENT__MODE` — the CI matrix's whole
///     teeth depend on it: if the fixture silently ignored the leg's mode,
///     the Cloud leg would run OnPrem everywhere and stay green while proving
///     nothing (roadmap §4.2 rule 4).
///
/// Both mode-specific tests boot their OWN host via `CreateModeHost` rather
/// than asserting on the fixture: the fixture's mode follows the CI leg, so
/// "the fixture is OnPrem" is only true on the OnPrem leg.
/// </summary>
[Collection(ApiCollection.Name)]
public class AppInfoModeTests
{
    private readonly ApiTestFixture _fixture;

    public AppInfoModeTests(ApiTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task OnPrem_host_reports_OnPrem_mode_to_an_anonymous_caller()
    {
        // Fresh client, NO Authorization header — this is the login screen.
        using var host = _fixture.CreateModeHost("OnPrem");
        var anonymous = host.CreateClient();

        var response = await anonymous.GetAsync("/api/app-info/version");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<AppInfoDto>();
        Assert.NotNull(body);
        Assert.Equal("OnPrem", body!.Mode);
        Assert.False(string.IsNullOrWhiteSpace(body.Version));
    }

    [Fact]
    public async Task Cloud_host_reports_Cloud_mode_to_an_anonymous_caller()
    {
        using var host = _fixture.CreateModeHost("Cloud");
        var anonymous = host.CreateClient();

        var response = await anonymous.GetAsync("/api/app-info/version");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<AppInfoDto>();
        Assert.NotNull(body);
        Assert.Equal("Cloud", body!.Mode);
    }

    [Fact]
    public void Fixture_host_inherits_the_DEPLOYMENT__MODE_environment_variable()
    {
        // The CI matrix sets DEPLOYMENT__MODE per leg and the fixture — most
        // of the suite runs against it — must actually see it. If this ever
        // breaks, the Cloud leg silently runs OnPrem everywhere and the dual
        // matrix (§4.2 rule 4) becomes a green no-op. Also pins the other
        // direction: with the variable unset, the default must stay OnPrem
        // (rule 3: OnPrem is the default everywhere).
        var expected = Environment.GetEnvironmentVariable("DEPLOYMENT__MODE") ?? "OnPrem";
        var configured = _fixture.Factory.Services
            .GetRequiredService<IConfiguration>()["Deployment:Mode"] ?? "OnPrem";

        Assert.True(
            string.Equals(expected, configured, StringComparison.OrdinalIgnoreCase),
            $"Fixture mode '{configured}' does not match DEPLOYMENT__MODE '{expected}'.");
    }

    public sealed record AppInfoDto(string Version, string? Mode);
}
