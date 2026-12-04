namespace MasterPOS.Licensing;

/// <summary>Outcome of validating a license file against the local machine.</summary>
public enum LicenseStatus
{
    /// <summary>No License:PublicKey is configured, so enforcement is off.</summary>
    NotConfigured,

    /// <summary>license.dat was not found next to the API.</summary>
    NoLicense,

    /// <summary>license.dat exists but is not valid JSON / empty.</summary>
    Malformed,

    /// <summary>The RSA signature on the file does not verify with the configured public key.</summary>
    InvalidSignature,

    /// <summary>The file's machineHash does not match this machine.</summary>
    WrongMachine,

    /// <summary>Expiry date has passed.</summary>
    Expired,

    /// <summary>Issue date is in the future (clock skew between issuer and client).</summary>
    NotYetValid,

    /// <summary>Signature, machine binding and dates all check out.</summary>
    Valid,
}

/// <summary>Plain data carried by a signed license file, plus the canonical
/// string that the RSA signature covers.</summary>
public sealed record LicenseData
{
    public const int FormatVersion = 1;

    public required string Serial { get; init; }
    public required string LicensedTo { get; init; }
    public required string MachineHash { get; init; }
    public required DateTimeOffset IssuedAt { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>Deterministic string that both the signing tool and the API
    /// build identically from the parsed values, so the signature does not
    /// depend on JSON key order. Fields are pipe-separated and always in the
    /// same order; the format version is the first segment.</summary>
    public string ToCanonicalString() =>
        string.Join('|',
            FormatVersion.ToString(),
            Serial,
            LicensedTo,
            MachineHash,
            IssuedAt.ToString("O"),
            ExpiresAt.ToString("O"));
}

/// <summary>The on-disk license file: the data plus its base64 signature.</summary>
public sealed class LicenseFile
{
    public const int FormatVersion = 1;

    public int Format { get; init; } = LicenseData.FormatVersion;
    public required string Serial { get; init; }
    public required string LicensedTo { get; init; }
    public required string MachineHash { get; init; }
    public required DateTimeOffset IssuedAt { get; init; }
    public required DateTimeOffset ExpiresAt { get; init; }
    public required string Signature { get; init; }

    public LicenseData ToData() => new()
    {
        Serial = Serial,
        LicensedTo = LicensedTo,
        MachineHash = MachineHash,
        IssuedAt = IssuedAt,
        ExpiresAt = ExpiresAt,
    };

    public string ToJson() => System.Text.Json.JsonSerializer.Serialize(this, LicenseSerialization.Options);
}

/// <summary>Shared JSON options for reading/writing license files.</summary>
public static class LicenseSerialization
{
    public static System.Text.Json.JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = false,
    };
}