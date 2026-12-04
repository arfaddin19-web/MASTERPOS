using System.Text;
using MasterPOS.Licensing;

namespace MasterPOS.Tests;

/// <summary>Pure licensing tests — no SQL, no HTTP. Round-trips a signed
/// license through the same signer and validator the issuing tool and the
/// API use, and checks every failure mode the site can present.</summary>
public class LicensingTests
{
    private static readonly (string PrivatePem, string PublicB64) Keys = MachineFingerprintTestsHelper.GenerateKeys();

    private static LicenseFile Build(LicenseData data, string privatePem)
    {
        var signature = LicenseSigner.Sign(data, privatePem);
        return new LicenseFile
        {
            Serial = data.Serial,
            LicensedTo = data.LicensedTo,
            MachineHash = data.MachineHash,
            IssuedAt = data.IssuedAt,
            ExpiresAt = data.ExpiresAt,
            Signature = signature,
        };
    }

    private static LicenseData ValidData(string fingerprint, DateTimeOffset issuedAt, DateTimeOffset expiresAt) => new()
    {
        Serial = "MPOS-TEST-0001",
        LicensedTo = "Test Company",
        MachineHash = fingerprint,
        IssuedAt = issuedAt,
        ExpiresAt = expiresAt,
    };

    [Fact]
    public void Fingerprint_IsStableAndDeterministic()
    {
        var a = MachineFingerprint.Compute();
        var b = MachineFingerprint.Compute();
        Assert.False(string.IsNullOrWhiteSpace(a));
        Assert.Equal(a, b);
        Assert.Equal(64, a.Length); // SHA-256 hex
        Assert.True(a.All(c => Uri.IsHexDigit(c)));
    }

    [Fact]
    public void Valid_LicenseRoundTripsThroughSignerAndValidator()
    {
        var now = DateTimeOffset.UtcNow;
        var fp = MachineFingerprint.Compute();
        var data = ValidData(fp, now.AddDays(-1), now.AddDays(365));
        var json = Build(data, Keys.PrivatePem).ToJson();

        var result = LicenseValidator.Validate(json, Keys.PublicB64, fp, now);

        Assert.Equal(LicenseStatus.Valid, result.Status);
        Assert.NotNull(result.Data);
        Assert.Equal("MPOS-TEST-0001", result.Data!.Serial);
        Assert.Equal("Test Company", result.Data.LicensedTo);
    }

    [Fact]
    public void MissingFile_Or_EmptyJson_Is_NoLicense()
    {
        var fp = MachineFingerprint.Compute();
        Assert.Equal(LicenseStatus.NoLicense, LicenseValidator.Validate("", Keys.PublicB64, fp, DateTimeOffset.UtcNow).Status);
        Assert.Equal(LicenseStatus.NoLicense, LicenseValidator.Validate(null!, Keys.PublicB64, fp, DateTimeOffset.UtcNow).Status);
    }

    [Fact]
    public void NotConfigured_EmptyPublicKey_NeverBlocks()
    {
        var fp = MachineFingerprint.Compute();
        Assert.Equal(LicenseStatus.NotConfigured, LicenseValidator.Validate("", "", fp, DateTimeOffset.UtcNow).Status);
        Assert.Equal(LicenseStatus.NotConfigured, LicenseValidator.Validate("garbage", "", fp, DateTimeOffset.UtcNow).Status);
    }

    [Fact]
    public void TamperedFile_FailsSignature()
    {
        var now = DateTimeOffset.UtcNow;
        var fp = MachineFingerprint.Compute();
        var json = Build(ValidData(fp, now.AddDays(-1), now.AddDays(365)), Keys.PrivatePem).ToJson();
        var tampered = json.Replace("Test Company", "Evil Company");

        Assert.Equal(LicenseStatus.InvalidSignature, LicenseValidator.Validate(tampered, Keys.PublicB64, fp, now).Status);
    }

    [Fact]
    public void WrongMachine_BindingIsRejected()
    {
        var now = DateTimeOffset.UtcNow;
        var fp = MachineFingerprint.Compute();
        var otherMachine = new string('a', 64);
        var data = ValidData(fp, now.AddDays(-1), now.AddDays(365));
        data = data with { MachineHash = otherMachine };
        var json = Build(data, Keys.PrivatePem).ToJson();

        Assert.Equal(LicenseStatus.WrongMachine, LicenseValidator.Validate(json, Keys.PublicB64, fp, now).Status);
    }

    [Fact]
    public void Expired_LicenseIsDetected()
    {
        var now = DateTimeOffset.UtcNow;
        var fp = MachineFingerprint.Compute();
        var json = Build(ValidData(fp, now.AddDays(-400), now.AddDays(-30)), Keys.PrivatePem).ToJson();

        Assert.Equal(LicenseStatus.Expired, LicenseValidator.Validate(json, Keys.PublicB64, fp, now).Status);
    }

    [Fact]
    public void Valid_OnTheExpiryDay()
    {
        var now = new DateTimeOffset(2026, 9, 26, 12, 0, 0, TimeSpan.Zero);
        var fp = MachineFingerprint.Compute();
        // expires at end of 2026-09-26 -> still valid at noon that day
        var json = Build(ValidData(fp, now.AddDays(-1), new DateTimeOffset(2026, 9, 26, 23, 59, 59, TimeSpan.Zero)), Keys.PrivatePem).ToJson();

        Assert.Equal(LicenseStatus.Valid, LicenseValidator.Validate(json, Keys.PublicB64, fp, now).Status);
    }

    [Fact]
    public void MalformedJson_IsRejected()
    {
        var fp = MachineFingerprint.Compute();
        Assert.Equal(LicenseStatus.Malformed, LicenseValidator.Validate("<not json>", Keys.PublicB64, fp, DateTimeOffset.UtcNow).Status);
    }
}

/// <summary>Keypair generation for the test class, kept small and isolated.</summary>
file static class MachineFingerprintTestsHelper
{
    public static (string PrivatePem, string PublicB64) GenerateKeys()
    {
        var (publicB64, privatePem) = LicenseSigner.GenerateKeyPair();
        return (privatePem, publicB64);
    }
}