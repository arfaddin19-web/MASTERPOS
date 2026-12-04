using MasterPOS.Licensing;

namespace MasterPOS.Api.Licensing;

/// <summary>Current license state as the UI and middleware see it.</summary>
public sealed record LicenseStateDto(
    string Status,
    bool BlockRequests,
    string Message,
    string? Serial,
    string? LicensedTo,
    string? ExpiresAt,
    int? DaysLeft,
    bool PublicKeyConfigured,
    string MachineHash);

/// <summary>Singleton that holds the signed license file for this install:
/// loads it from disk next to the API exe, validates it (signature, machine
/// binding, expiry) and supports atomic replacement when a renewal is
/// uploaded. The on-disk file is the single source of truth — this service
/// only caches the last parsed result keyed by the file's timestamp, so an
/// admin replacing license.dat by hand takes effect on the next request.</summary>
public sealed class LicenseService
{
    private const string RenewalContact = "9869093168";

    private readonly string _path;
    private readonly string _publicKey;
    private readonly string _expectedFingerprint;
    private readonly object _sync = new();

    private string? _cachedJson;
    private DateTime _cachedWriteTimeUtc;
    private long _cachedLength = -1;

    public LicenseService(IConfiguration configuration)
    {
        var section = configuration.GetSection("License");
        _publicKey = section["PublicKey"]?.Trim() ?? string.Empty;
        var filePath = section["FilePath"];
        if (string.IsNullOrWhiteSpace(filePath))
            filePath = "license.dat";
        if (!Path.IsPathRooted(filePath))
            filePath = Path.Combine(AppContext.BaseDirectory, filePath);
        _path = filePath;
        _expectedFingerprint = MachineFingerprint.Compute();
    }

    public string ExpectedFingerprint => _expectedFingerprint;

    public LicenseStateDto GetState()
    {
        var validation = ValidateCurrent();
        return ToDto(validation);
    }

    /// <summary>True when the API should refuse business requests until a
    /// valid license is present. Licensing disabled (no public key) never
    /// blocks, so upgraded sites keep working until keys are rolled out.</summary>
    public bool NeedsBlocking() => GetState().BlockRequests;

    /// <summary>Replaces the on-disk license with freshly uploaded bytes and
    /// returns the new state. Writes atomically so a crash mid-write cannot
    /// leave a half-length file that validates as Malformed.</summary>
    public LicenseStateDto Apply(byte[] fileBytes)
    {
        if (fileBytes.Length == 0)
            return GetState();

        lock (_sync)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? ".");
            var temp = _path + ".tmp";
            File.WriteAllBytes(temp, fileBytes);
            File.Move(temp, _path, overwrite: true);
            _cachedJson = null;
        }
        return GetState();
    }

    private LicenseValidation ValidateCurrent()
    {
        lock (_sync)
        {
            var json = ReadCached();
            return LicenseValidator.Validate(json, _publicKey, _expectedFingerprint, DateTimeOffset.UtcNow);
        }
    }

    private string? ReadCached()
    {
        if (!File.Exists(_path))
        {
            _cachedJson = null;
            _cachedLength = -1;
            return null;
        }
        var info = new FileInfo(_path);
        if (_cachedJson != null && info.LastWriteTimeUtc == _cachedWriteTimeUtc && info.Length == _cachedLength)
            return _cachedJson;

        _cachedJson = File.ReadAllText(_path);
        _cachedWriteTimeUtc = info.LastWriteTimeUtc;
        _cachedLength = info.Length;
        return _cachedJson;
    }

    private LicenseStateDto ToDto(LicenseValidation validation)
    {
        var status = validation.Status;
        var data = validation.Data;
        var configured = !string.IsNullOrWhiteSpace(_publicKey);

        var message = status switch
        {
            LicenseStatus.Valid => "License is active.",
            LicenseStatus.NotConfigured => "Licensing is not configured on this server.",
            LicenseStatus.NoLicense => $"This system is not activated. Please contact MPOS at {RenewalContact} for activation.",
            LicenseStatus.Malformed => "The license file is invalid or corrupted.",
            LicenseStatus.InvalidSignature => "The license file is invalid or corrupted.",
            LicenseStatus.WrongMachine => "This license was issued for a different machine.",
            LicenseStatus.NotYetValid => "The license start date is in the future.",
            LicenseStatus.Expired => $"The license has expired. Please contact MPOS at {RenewalContact} for renewal.",
            _ => "Unknown license state.",
        };

        var daysLeft = data == null ? null as int? : Math.Max(0, (data.ExpiresAt - DateTimeOffset.UtcNow).Days);

        return new LicenseStateDto(
            Status: status.ToString(),
            BlockRequests: status is not (LicenseStatus.Valid or LicenseStatus.NotConfigured),
            Message: message,
            Serial: data?.Serial,
            LicensedTo: data?.LicensedTo,
            ExpiresAt: data?.ExpiresAt.ToString("O"),
            DaysLeft: daysLeft,
            PublicKeyConfigured: configured,
            MachineHash: _expectedFingerprint);
    }
}