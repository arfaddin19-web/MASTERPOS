using MasterPOS.Application.Utility;
using Xunit;

namespace MasterPOS.Tests;

/// <summary>Pure-function tests for the eSewa INTENT signature + environment
/// logic in <see cref="EsewaQrService"/>. No DB, no network — the expected
/// signatures are the ones validated live against eSewa's sandbox (rc realm)
/// in September 2026, so a canonical-string drift fails here before any real
/// money passes through a signing mismatch.</summary>
public class EsewaQrTests
{
    // Merchant sandbox creds used by the probe that produced the vectors.
    private const string AccessKey = "LB0REg8HUSw3MTYrI1s6JTE8Kyc6JyAqJiA3MQ==";
    private const string ProductCode = "INTENT";

    [Fact]
    public void Book_signature_matches_the_validated_sandbox_vector()
    {
        var signature = EsewaQrService.BuildBookSignature(AccessKey, ProductCode, "100", "txn-20251220-001");
        Assert.Equal("oVRo2ZkjNpbt5vKs7RSNx1OCcewDaVssoguWsG31HMA=", signature);
    }

    [Fact]
    public void Book_signature_changes_when_any_signed_field_changes()
    {
        Assert.NotEqual(
            EsewaQrService.BuildBookSignature(AccessKey, ProductCode, "100", "txn-20251220-001"),
            EsewaQrService.BuildBookSignature(AccessKey, ProductCode, "150", "txn-20251220-001"));
        Assert.NotEqual(
            EsewaQrService.BuildBookSignature(AccessKey, ProductCode, "100", "txn-20251220-001"),
            EsewaQrService.BuildBookSignature(AccessKey, ProductCode, "100", "txn-20251220-002"));
    }

    [Fact]
    public void Status_signature_matches_the_validated_sandbox_vector()
    {
        // booking_id / correlation_id are the values the September 2026 probe
        // fetched from a real rc-realm booking.
        var signature = EsewaQrService.BuildStatusSignature(
            AccessKey, "zEpEt_sjkV8ohz7AzRCuDVL2ilSQCJtmvkxZwtTjMJsBxmH2", ProductCode, "01M3J0NF5E89Q8R1BNNXRAVSAG");
        Assert.Equal("nTuGAfrQg42CHc8rAYfQliJvk1o3rSesdhWtvncNzA4=", signature);
    }

    [Theory]
    [InlineData("rc")]
    [InlineData("RC")]
    [InlineData(" rc ")]
    public void EndpointFor_rc_uses_the_sandbox_host(string environment)
    {
        Assert.Equal(EsewaQrService.RcEndpoint, EsewaQrService.EndpointFor(environment));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("live")]
    [InlineData("LIVE")]
    public void EndpointFor_non_rc_uses_the_live_host(string environment)
    {
        Assert.Equal(EsewaQrService.LiveEndpoint, EsewaQrService.EndpointFor(environment));
    }

    [Theory]
    [InlineData("COMPLETED")]
    [InlineData("completed")]
    [InlineData("SUCCESS")]
    [InlineData("success")]
    [InlineData("paid")]
    [InlineData("true")]
    public void IsPaid_accepts_settled_states(string state)
    {
        Assert.True(EsewaQrService.IsPaid(state));
    }

    [Theory]
    [InlineData("INITIATED")]
    [InlineData("PENDING")]
    [InlineData("CANCELLED")]
    [InlineData("canceled")]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public void IsPaid_rejects_booked_but_unsettled_states(string? state)
    {
        Assert.False(EsewaQrService.IsPaid(state));
    }
}