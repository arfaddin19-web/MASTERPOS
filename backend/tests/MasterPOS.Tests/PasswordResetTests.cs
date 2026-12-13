using System.Net;
using System.Text;
using System.Text.Json;
using MasterPOS.Application.Auth;
using MasterPOS.Domain.Auth;
using MasterPOS.Infrastructure.Persistence;
using MasterPOS.Tests.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MasterPOS.Tests;

/// <summary>
/// Self-service password reset by emailed OTP.
///
/// <para>The SMTP transport is SWAPPED for a capturing fake so the whole HTTP
/// flow can be driven end to end: the production path withdraws a code the
/// moment delivery fails (a code nobody received must not stay usable), which
/// means with a real unconfigured SMTP no test could ever obtain a valid code
/// and reach the verify step at all.</para>
///
/// <para>Every test boots its OWN host via <c>CreateModeHost</c> rather than
/// touching the shared fixture host -- replacing IEmailSender on the shared one
/// would leak the fake into every other test in the collection.</para>
/// </summary>
[Collection(ApiCollection.Name)]
public class PasswordResetTests(ApiTestFixture fixture)
{
    private HttpClient Client => fixture.AdminClient;

    /// <summary>Captures what would have been emailed and reports itself as
    /// configured, so the service runs its real code-generation path.</summary>
    private sealed class FakeEmailSender : IEmailSender
    {
        public bool IsConfigured => true;
        public string? LastTo { get; private set; }
        public string? LastBody { get; private set; }
        public int Sends { get; private set; }

        public Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
        {
            LastTo = to;
            LastBody = body;
            Sends++;
            return Task.CompletedTask;
        }

        /// <summary>The 6-digit code out of the plain-text body.</summary>
        public string Code =>
            System.Text.RegularExpressions.Regex.Match(LastBody ?? string.Empty, @"code is: (\d{6})")
                .Groups[1].Value;
    }

    private static WebApplicationFactory<Program> HostWithFakeEmail(
        ApiTestFixture fixture, FakeEmailSender fake, string mode = "OnPrem")
    {
        // WithWebHostBuilder composes onto the mode host CreateModeHost already
        // built, so the extra settings still apply and the fake replaces the
        // real transport before the first request.
        return fixture.CreateModeHost(mode).WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(fake);
            }));
    }

    /// <summary>Creates a throwaway account with an email on file. The fixture
    /// admin is deliberately NOT used: resetting its password would break every
    /// other test that logs in with the fixture credentials.</summary>
    private async Task<(string Username, string Password, string Email)> CreateResetUserAsync()
    {
        const string initial = "Initial-Pw-9021!";
        var username = $"reset-{Guid.NewGuid():N}"[..18];
        var email = $"{username}@reset-test.local";

        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MasterPosDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<User>>();

        var admin = await db.Users.IgnoreQueryFilters()
            .FirstAsync(u => u.Username == ApiTestFixture.AdminUsername && !u.IsDeleted);

        var user = new User
        {
            Id = Guid.NewGuid(),
            CompanyId = admin.CompanyId,
            RoleId = admin.RoleId,
            FullName = "Password Reset Test",
            Username = username,
            Email = email,
            IsActive = true,
        };
        user.PasswordHash = hasher.HashPassword(user, initial);

        db.Users.Add(user);
        await db.SaveChangesAsync();

        return (username, initial, email);
    }

    private static StringContent Json(object body) =>
        new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    [Fact]
    public async Task Unconfigured_smtp_refuses_every_username_identically()
    {
        // No Auth:Smtp on this host, so the transport is NOT configured. The
        // check happens before any account lookup, so a real username and a
        // made-up one must be answered byte-for-byte the same -- otherwise this
        // anonymous endpoint would tell an attacker which usernames exist.
        using var host = fixture.CreateModeHost("OnPrem");
        var client = host.CreateClient();

        var known = await client.PostAsync("/api/auth/forgot-password",
            Json(new { username = ApiTestFixture.AdminUsername }));
        var unknown = await client.PostAsync("/api/auth/forgot-password",
            Json(new { username = "nobody-at-all-xyz" }));

        Assert.Equal(HttpStatusCode.BadRequest, known.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        var knownBody = await known.Content.ReadAsStringAsync();
        var unknownBody = await unknown.Content.ReadAsStringAsync();
        Assert.Equal(knownBody, unknownBody);
        Assert.Contains("not configured", knownBody, StringComparison.OrdinalIgnoreCase);
        // The answer must not echo the username back -- nothing about the
        // account may appear in it, configured or not.
        Assert.DoesNotContain(ApiTestFixture.AdminUsername, knownBody);
    }

    [Fact]
    public async Task A_full_reset_round_trip_sets_a_new_password()
    {
        var (username, initial, email) = await CreateResetUserAsync();
        var fake = new FakeEmailSender();
        using var host = HostWithFakeEmail(fixture, fake);
        var client = host.CreateClient();

        // 1) ask for a code
        var ask = await client.PostAsync("/api/auth/forgot-password", Json(new { username }));
        Assert.Equal(HttpStatusCode.OK, ask.StatusCode);
        var askBody = await ask.Content.ReadAsStringAsync();
        // The fixed sentence -- no hint that this account exists or has an email.
        Assert.Contains("If an account with that username has an email on file", askBody);

        // 2) it was addressed to the profile email and carries a 6-digit code
        Assert.Equal(1, fake.Sends);
        Assert.Equal(email, fake.LastTo);
        Assert.Matches(@"\d{6}", fake.Code);

        // 3) trade it for a new password
        const string replacement = "Brand-New-Pw-7788!";
        var reset = await client.PostAsync("/api/auth/reset-password",
            Json(new { username, code = fake.Code, newPassword = replacement }));
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);

        // 4) the OLD password no longer works and the NEW one does
        var oldLogin = await client.PostAsync("/api/auth/login",
            Json(new { username, password = initial }));
        Assert.Equal(HttpStatusCode.Unauthorized, oldLogin.StatusCode);

        var newLogin = await client.PostAsync("/api/auth/login",
            Json(new { username, password = replacement }));
        Assert.Equal(HttpStatusCode.OK, newLogin.StatusCode);

        // 5) the code is single-use: replaying it must fail
        var replay = await client.PostAsync("/api/auth/reset-password",
            Json(new { username, code = fake.Code, newPassword = "Another-Pw-5566!" }));
        Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
    }

    [Fact]
    public async Task A_wrong_code_is_refused_and_leaves_the_password_alone()
    {
        var (username, initial, _) = await CreateResetUserAsync();
        var fake = new FakeEmailSender();
        using var host = HostWithFakeEmail(fixture, fake);
        var client = host.CreateClient();

        await client.PostAsync("/api/auth/forgot-password", Json(new { username }));
        Assert.Equal(1, fake.Sends);

        // Deliberately not the code that was sent.
        var wrong = "000000" == fake.Code ? "111111" : "000000";
        var reset = await client.PostAsync("/api/auth/reset-password",
            Json(new { username, code = wrong, newPassword = "Should-Not-Apply-1!" }));
        Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);

        // The original password still signs in -- nothing was changed.
        var login = await client.PostAsync("/api/auth/login",
            Json(new { username, password = initial }));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task A_password_under_six_characters_is_refused()
    {
        var (username, _, _) = await CreateResetUserAsync();
        var fake = new FakeEmailSender();
        using var host = HostWithFakeEmail(fixture, fake);
        var client = host.CreateClient();

        await client.PostAsync("/api/auth/forgot-password", Json(new { username }));

        var reset = await client.PostAsync("/api/auth/reset-password",
            Json(new { username, code = fake.Code, newPassword = "abc" }));
        Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
        Assert.Contains("6 characters", await reset.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task An_unknown_username_gets_the_same_success_as_a_real_one()
    {
        // Once SMTP IS configured, every account state must still be
        // indistinguishable: a caller holding no code learns nothing from the
        // difference between "no such user", "no email on file" and "sent".
        // Uses a purpose-made account rather than the fixture admin, because
        // the fixture admin may have no email on file -- in which case no send
        // would happen and the assertion below would be testing nothing.
        var (username, _, _) = await CreateResetUserAsync();
        var fake = new FakeEmailSender();
        using var host = HostWithFakeEmail(fixture, fake);
        var client = host.CreateClient();

        var real = await client.PostAsync("/api/auth/forgot-password",
            Json(new { username }));
        var bogus = await client.PostAsync("/api/auth/forgot-password",
            Json(new { username = "definitely-not-a-user-xyz" }));

        Assert.Equal(HttpStatusCode.OK, real.StatusCode);
        Assert.Equal(HttpStatusCode.OK, bogus.StatusCode);
        Assert.Equal(
            await real.Content.ReadAsStringAsync(),
            await bogus.Content.ReadAsStringAsync());

        // Only the real one may have produced a send.
        Assert.Equal(1, fake.Sends);
    }

    /// <summary>Cloud leg only: the tenant hint must actually be threaded
    /// through, or Cloud answers "Organisation code is required." before it can
    /// even look for the username. Skipped on the OnPrem leg, where the fixture
    /// company has no slug to send.</summary>
    [Fact]
    public async Task Cloud_mode_resolves_the_tenant_from_the_org_hint()
    {
        var org = fixture.FixtureOrg;
        if (string.IsNullOrEmpty(org)) return; // OnPrem fixture: nothing to prove here

        var (username, _, _) = await CreateResetUserAsync();
        var fake = new FakeEmailSender();
        using var host = HostWithFakeEmail(fixture, fake, mode: "Cloud");
        var client = host.CreateClient();

        var ask = await client.PostAsync("/api/auth/forgot-password",
            Json(new { username, org }));
        Assert.Equal(HttpStatusCode.OK, ask.StatusCode);
        Assert.Equal(1, fake.Sends);

        var reset = await client.PostAsync("/api/auth/reset-password",
            Json(new { username, code = fake.Code, newPassword = "Cloud-Reset-Pw-4455!", org }));
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
    }
}
