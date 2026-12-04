using System.Net;
using System.Net.Http.Json;
using MasterPOS.Tests.Testing;

namespace MasterPOS.Tests;

/// <summary>
/// The auth rate-limit policy (public-internet hardening; Phase 6's
/// AddRateLimiting pulled forward by cloud exposure). The policy's two
/// load-bearing rules are pinned here:
///
///  1. WITH an X-Forwarded-For header (production: everything arriving via
///     nginx), requests are limited per the LAST entry — the address OUR
///     proxy appended, which a client cannot forge through the proxy —
///     so a flood from one IP gets 429s after the window's permit.
///  2. WITHOUT the header (the TestServer suite, direct LAN calls), there
///     is NO limit: this is what keeps the ~30 fixture/test logins of a
///     normal suite run from ever tripping the policy, in either CI mode.
///
/// A rotating FIRST entry with a fixed last entry must NOT dodge the limit
/// (that would be the XFF-prepending bypass).
/// </summary>
[Collection(ApiCollection.Name)]
public class AuthRateLimitTests
{
    private readonly ApiTestFixture _fixture;

    public AuthRateLimitTests(ApiTestFixture fixture) => _fixture = fixture;

    private static async Task<HttpStatusCode> AttemptLoginAsync(HttpClient client, string? forwardedFor)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { org = (string?)null, username = "nobody", password = "Wrong!Pass123" }),
        };
        if (forwardedFor is not null)
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", forwardedFor);
        using var response = await client.SendAsync(request);
        return response.StatusCode;
    }

    [Fact]
    public async Task Login_flood_behind_the_proxy_is_limited_per_client_ip()
    {
        using var host = _fixture.CreateModeHost("Cloud");
        var client = host.CreateClient();

        // 30 permits / 15 s: attempts 1..30 pass the limiter (they fail
        // auth with 401, which is fine — the limiter runs first), attempt
        // 31 must be rejected with 429 before any credential work.
        HttpStatusCode last = HttpStatusCode.OK;
        for (var i = 1; i <= 31; i++)
            last = await AttemptLoginAsync(client, "203.0.113.7");

        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    [Fact]
    public async Task A_rotating_first_xff_entry_cannot_dodge_the_limit()
    {
        using var host = _fixture.CreateModeHost("Cloud");
        var client = host.CreateClient();

        // Attacker prepends a fresh fake client every time; nginx's real
        // append (the LAST entry) stays the same, so the partition holds.
        HttpStatusCode last = HttpStatusCode.OK;
        for (var i = 1; i <= 31; i++)
            last = await AttemptLoginAsync(client, $"198.51.100.{i % 250}, 203.0.113.8");

        Assert.Equal(HttpStatusCode.TooManyRequests, last);
    }

    [Fact]
    public async Task Requests_without_the_header_are_never_limited()
    {
        using var host = _fixture.CreateModeHost("Cloud");
        var client = host.CreateClient();

        // 35 > the 30-permit window: if the no-header path were limited,
        // this would end on 429. It must end on a plain auth answer.
        HttpStatusCode last = HttpStatusCode.OK;
        for (var i = 1; i <= 35; i++)
            last = await AttemptLoginAsync(client, null);

        Assert.NotEqual(HttpStatusCode.TooManyRequests, last);
    }
}
