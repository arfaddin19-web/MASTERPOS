using System.Text.Json;

namespace MasterPOS.Licensing;

/// <summary>The outcome of validating a license file.</summary>
public sealed record LicenseValidation(LicenseStatus Status, LicenseData? Data);

/// <summary>Pure validation of a license file: parse, verify signature, check
/// machine binding and dates. No I/O except reading the bytes the caller
/// provides, so the API and the tests can drive it identically.</summary>
public static class LicenseValidator
{
    /// <summary>Validates a license file from disk bytes (or an empty array if
    /// the file was missing). Empty public key means licensing is disabled.</summary>
    public static LicenseValidation Validate(
        string? licenseJson,
        string publicKeyBase64,
        string expectedFingerprint,
        DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(publicKeyBase64))
            return new LicenseValidation(LicenseStatus.NotConfigured, null);

        if (string.IsNullOrWhiteSpace(licenseJson))
            return new LicenseValidation(LicenseStatus.NoLicense, null);

        LicenseFile file;
        try
        {
            file = JsonSerializer.Deserialize<LicenseFile>(licenseJson, LicenseSerialization.Options)
                ?? throw new JsonException("empty license file");
        }
        catch (Exception)
        {
            return new LicenseValidation(LicenseStatus.Malformed, null);
        }

        if (file.Format != LicenseFile.FormatVersion)
            return new LicenseValidation(LicenseStatus.Malformed, null);

        var data = file.ToData();

        if (!LicenseSigner.VerifySignature(publicKeyBase64, data, file.Signature))
            return new LicenseValidation(LicenseStatus.InvalidSignature, data);

        if (!string.Equals(data.MachineHash, expectedFingerprint, StringComparison.OrdinalIgnoreCase))
            return new LicenseValidation(LicenseStatus.WrongMachine, data);

        if (now < data.IssuedAt)
            return new LicenseValidation(LicenseStatus.NotYetValid, data);

        if (now > data.ExpiresAt)
            return new LicenseValidation(LicenseStatus.Expired, data);

        return new LicenseValidation(LicenseStatus.Valid, data);
    }
}