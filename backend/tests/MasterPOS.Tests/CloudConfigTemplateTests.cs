using System.Text.Json;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// The cloud config split (SAAS-ROADMAP Phase 2): a committed
/// `appsettings.Cloud.json` template carries the Cloud mode and the LOCAL-
/// server-only settings' absence — no cert password, no pfx path, no LAN
/// CORS allowlist — and ships every secret BLANK so a cloud install cannot
/// boot with a committed credential. Activation is the standard
/// `ASPNETCORE_ENVIRONMENT=Cloud` mechanism, not a hand-edited config.
///
/// The two blank-means-missing rules are pinned here because their whole
/// value is the FAILURE MODE: a blank must stop boot with a clear message
/// naming the secret store, instead of failing later at first query (bad
/// connection string) or first login (an empty signing key that IdentityModel
/// rejects with a cryptic IDX error — or worse, the committed placeholder
/// actually working and being deployed).
/// </summary>
[Collection(ApiCollection.Name)]
public class CloudConfigTemplateTests
{
    private readonly ApiTestFixture _fixture;

    public CloudConfigTemplateTests(ApiTestFixture fixture) => _fixture = fixture;

    [Fact]
    public void Cloud_template_is_copied_to_the_build_output_and_declares_no_local_server_settings()
    {
        // The Web SDK's appsettings*.json glob must keep picking it up — if
        // this fails after adding a new config file, check the content glob.
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.Cloud.json");
        Assert.True(File.Exists(path),
            $"appsettings.Cloud.json was not copied to the build output ({path}).");

        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var root = doc.RootElement;

        // One knob activates the whole file: ASPNETCORE_ENVIRONMENT=Cloud.
        Assert.Equal("Cloud", root.GetProperty("Deployment").GetProperty("Mode").GetString());

        // Secrets: intentionally blank → must come from the host's env/secret
        // store, and Program.cs refuses to boot until they do.
        Assert.Equal(string.Empty, root.GetProperty("ConnectionStrings").GetProperty("Default").GetString());
        Assert.Equal(string.Empty, root.GetProperty("Jwt").GetProperty("SigningKey").GetString());

        // No self-signed pfx tooling on the cloud path: empty HttpsUrl makes
        // Program.cs skip the HTTPS listener entirely (TLS terminates at the
        // reverse proxy), and there is no cert file to load.
        var server = root.GetProperty("Server");
        Assert.Equal(string.Empty, server.GetProperty("HttpsUrl").GetString());
        Assert.Equal(string.Empty, server.GetProperty("CertPath").GetString());
        Assert.Equal(string.Empty, server.GetProperty("CertPassword").GetString());

        // No LAN CORS allowlist (the on-prem artifact): an empty array means
        // no CORS policy is registered at all — the SPA is same-origin.
        Assert.Empty(root.GetProperty("Cors").GetProperty("AllowedOrigins").EnumerateArray());

        // No license.dat exists on a cloud host — a non-blank public key
        // with no license would 402-block every endpoint until Phase 5
        // replaces the fingerprint gate with subscription state. Blank =
        // enforcement off (the same value the test fixture uses).
        Assert.Equal(string.Empty, root.GetProperty("License").GetProperty("PublicKey").GetString());
    }

    [Fact]
    public void A_blank_signing_key_refuses_to_boot_with_a_clear_message()
    {
        // UseSetting outranks appsettings.json (the same mechanism every
        // mode-pinned host relies on), so the template's blank-means-missing
        // rule gets exercised against the committed placeholder. Deliberately
        // NOT disposed: the host never finishes building, and disposing a
        // half-built WebApplicationFactory is not a path worth taking in a
        // test.
        var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder => builder
                .UseSetting("Jwt:SigningKey", "   ")
                .UseSetting("ConnectionStrings:Default", ApiTestFixture.ConnectionString)
                .UseSetting("License:PublicKey", string.Empty)
                .UseSetting("Logging:EventLog:LogLevel:Default", "None"));

        // Manual try/catch rather than Assert.ThrowsAny: CreateClient returns
        // HttpClient (not Task), which trips xUnit's obsolete Func<Task>
        // overload, and the exception may be wrapped by the host builder —
        // ToString() below surfaces the message either way.
        Exception? caught = null;
        try { factory.CreateClient(); }
        catch (Exception ex) { caught = ex; }

        Assert.NotNull(caught);
        Assert.Contains("Jwt:SigningKey", caught!.ToString());
        Assert.Contains("secret store", caught.ToString());
    }
}
