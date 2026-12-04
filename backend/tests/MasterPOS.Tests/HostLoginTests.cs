using System.Net;
using System.Net.Http.Json;
using MasterPOS.Application.Auth;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MasterPOS.Tests;

/// <summary>
/// Branded-host tenant resolution (the 11/24/2026 answer to "clients won't
/// type an org code, and shared usernames must never land anyone in another
/// business"): the request's Host header names the tenant
/// (`kathmanducafe.mpossoftware.com` → slug `kathmanducafe`), the login
/// page skips the org field, and the username lookup is still scoped to the
/// HOST's company — so identical credentials in two tenants can never cross.
///
/// What is pinned here:
///  1. Cloud + branded host + NO org field → logs into the host's company;
///  2. wrong password on a branded host → the vague 401 (still scoped);
///  3. hosts that cannot name a tenant (unknown label, bare IP, `www`, apex)
///     FALL BACK to the org-field contract unchanged (400 "required");
///  4. app-info advertises the host tenant (this is what hides the field);
///  5. OnPrem ignores the host entirely — byte-for-byte Phase-1 login.
/// </summary>
[Collection(ApiCollection.Name)]
public class HostLoginTests
{
    private readonly ApiTestFixture _fixture;

    public HostLoginTests(ApiTestFixture fixture) => _fixture = fixture;

    /// <summary>The fixture company's CURRENT slug — whatever it is (both
    /// legs keep it valid; Cloud mode ensures it at fixture init), it is the
    /// label a branded host must carry.</summary>
    private async Task<string> FixtureSlugAsync()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var slug = await db.Companies
            .Where(c => c.Id == _fixture.CompanyId)
            .Select(c => c.Slug)
            .SingleAsync();
        Assert.False(string.IsNullOrWhiteSpace(slug),
            "fixture company has no slug — branded-host tests need one");
        return slug!;
    }

    private static async Task<HttpResponseMessage> LoginWithHostAsync(
        WebApplicationFactory<Program> host, string hostHeader, object body)
    {
        var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Host = hostHeader;
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Branded_host_logs_in_with_no_org_field_at_all()
    {
        var slug = await FixtureSlugAsync();
        using var host = _fixture.CreateModeHost("Cloud");

        // Exactly what the branded login page sends: username+password, no
        // org — the Host header IS the tenant.
        var response = await LoginWithHostAsync(host,
            $"{slug}.mpossoftware.test",
            new { username = ApiTestFixture.AdminUsername, password = ApiTestFixture.AdminPassword });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.ReadAsAsync<LoginResponse>();
        Assert.Equal(_fixture.CompanyId, login.CompanyId);
    }

    [Fact]
    public async Task Branded_host_wrong_password_stays_vague_and_scoped()
    {
        var slug = await FixtureSlugAsync();
        using var host = _fixture.CreateModeHost("Cloud");

        var response = await LoginWithHostAsync(host,
            $"{slug}.mpossoftware.test",
            new { username = ApiTestFixture.AdminUsername, password = "definitely-wrong" });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        // The §4.6 rule: never "company not found" — a branded host must
        // not become a tenant-existence oracle either.
        Assert.Contains("Invalid username or password",
            await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Hosts_that_name_no_tenant_fall_back_to_the_org_field()
    {
        using var host = _fixture.CreateModeHost("Cloud");

        foreach (var badHost in new[]
        {
            "nonexistent.mpossoftware.test",   // well-formed label, no such company
            "163.47.151.148",                 // bare IP (all-digit first label)
            $"www.{await FixtureSlugAsync()}.mpossoftware.test", // www convention
        })
        {
            var response = await LoginWithHostAsync(host, badHost,
                new { username = ApiTestFixture.AdminUsername, password = ApiTestFixture.AdminPassword });
            // AuthController maps every AppException to 401 — the message
            // (not the status) carries the "org required" distinction.
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Contains("Organisation code is required",
                await response.Content.ReadAsStringAsync());
        }
    }

    [Fact]
    public async Task AppInfo_advertises_the_host_tenant_so_the_form_can_hide_the_field()
    {
        var slug = await FixtureSlugAsync();
        using var host = _fixture.CreateModeHost("Cloud");

        // Branded host → org/orgName present (form hides the field, shows
        // the name); bare host → absent (form renders the org field).
        using var branded = new HttpRequestMessage(HttpMethod.Get, "/api/app-info/version");
        branded.Headers.Host = $"{slug}.mpossoftware.test";
        var brandedResp = await host.CreateClient().SendAsync(branded);
        var brandedBody = await brandedResp.ReadAsAsync<AppInfoDto>();
        Assert.Equal(slug, brandedBody.Org);
        Assert.False(string.IsNullOrWhiteSpace(brandedBody.OrgName));

        using var bare = new HttpRequestMessage(HttpMethod.Get, "/api/app-info/version");
        bare.Headers.Host = "163.47.151.148";
        var bareResp = await host.CreateClient().SendAsync(bare);
        var bareBody = await bareResp.ReadAsAsync<AppInfoDto>();
        Assert.True(string.IsNullOrEmpty(bareBody.Org),
            "a bare IP must not advertise a tenant");
    }

    [Fact]
    public async Task OnPrem_ignores_the_host_entirely()
    {
        // Byte-for-byte Phase-1 behaviour: an OnPrem box behind any name
        // still wants the original username-only login — a branded host
        // must neither REQUIRE an org (Cloud's rule) nor change the outcome:
        // the fixture admin simply logs in, exactly as with no host at all.
        var slug = await FixtureSlugAsync();
        using var host = _fixture.CreateModeHost("OnPrem");

        var response = await LoginWithHostAsync(host,
            $"{slug}.mpossoftware.test",
            new { username = ApiTestFixture.AdminUsername, password = ApiTestFixture.AdminPassword });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.ReadAsAsync<LoginResponse>();
        Assert.Equal(_fixture.CompanyId, login.CompanyId);

        // And app-info must NOT advertise a host tenant on OnPrem (nothing
        // about the login form may change there).
        using var info = new HttpRequestMessage(HttpMethod.Get, "/api/app-info/version");
        info.Headers.Host = $"{slug}.mpossoftware.test";
        var infoBody = await (await host.CreateClient().SendAsync(info))
            .ReadAsAsync<AppInfoDto>();
        Assert.True(string.IsNullOrEmpty(infoBody.Org));
    }

    private sealed record AppInfoDto(string Version, string Mode, string? Org, string? OrgName);
}
