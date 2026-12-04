using System.Text.Json;

namespace MasterPOS.PrintAgent.Core;

/// <summary>
/// The agent's whole persistent state — one `agentsettings.json` on the
/// shop box (PRINT-AGENT-PROTOCOL §10.2). ServerUrl is written by
/// provision.ps1 at install; Token/DeviceId are filled by the first-run
/// enrollment wizard. Nothing here is a credential for anything BUT this
/// agent: the token only ever calls /api/print/agent/*, and revocation
/// lives server-side on the DeviceBindings row.
/// </summary>
public sealed class AgentConfig
{
    public string ServerUrl { get; set; } = string.Empty;
    public string Token { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public string AgentName { get; set; } = Environment.MachineName;

    /// <summary>Used when a job's Printer is empty (cloud enqueue with no
    /// printer configured — protocol §7.3). Empty = the Windows default.</summary>
    public string DefaultPrinter { get; set; } = string.Empty;

    // Mirror of the API install's PrintJobs:* keys — the agent composes the
    // bytes itself, so it needs the same buzzer/feed tuning. provision.ps1
    // copies the values from the API's appsettings when provisioning an
    // install that already has them (defaults here match the API's code
    // defaults; see BackgroundPrintService / Buzzer).
    public string BuzzerCommandHex { get; set; } = string.Empty;
    public int FeedLinesBeforeCut { get; set; } = 6;

    /// <summary>Long-poll hold (protocol §5); the server clamps to ≤30 s.</summary>
    public int WaitSeconds { get; set; } = 20;

    /// <summary>Where the completed-job ids are recorded (the double-print
    /// guard, §10.4). Empty = the default under ProgramData.</summary>
    public string DedupePath { get; set; } = string.Empty;

    /// <summary>The path this config was loaded from (or should save to) —
    /// set by <see cref="Load"/> so a SECOND agent instance launched with
    /// `--config <path>` (the two-agents-one-printer QA scenario, or two
    /// agents on one box) keeps writing where it was read from instead of
    /// silently falling back to the machine-wide default.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string? LoadedPath { get; private set; }

    /// <summary>The default location: %ProgramData%\MasterPOS\PrintAgent\ —
    /// machine-wide, survives per-user logon changes, writable without
    /// elevation (created on first save).</summary>
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
        "MasterPOS", "PrintAgent", "agentsettings.json");

    /// <summary>Dedupe file location: the agent's own config directory
    /// (ProgramData by default; next to a `--config` file when a second
    /// instance runs with its own path — two instances on one machine then
    /// still share NOTHING, while the default path's behaviour is unchanged
    /// from what shipped).</summary>
    public string ResolveDedupePath()
    {
        if (!string.IsNullOrWhiteSpace(DedupePath))
            return DedupePath;
        var dir = LoadedPath is not null ? Path.GetDirectoryName(LoadedPath) : null;
        if (string.IsNullOrEmpty(dir))
            dir = Path.GetDirectoryName(DefaultPath);
        return Path.Combine(dir ?? ".", "completed.txt");
    }

    /// <summary>Reads the config; a missing file yields defaults (first run
    /// → the wizard). Never throws on a corrupt file: the wizard can always
    /// rewrite it, and refusing to start over a typo'd JSON would leave the
    /// shop with no printing and nothing on screen.</summary>
    public static AgentConfig Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
            {
                var config = JsonSerializer.Deserialize<AgentConfig>(
                    File.ReadAllText(path), JsonOptions)
                    ?? new AgentConfig();
                config.LoadedPath = path;
                config.Normalize();
                return config;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // fall through to defaults — the wizard rewrites on next save
        }
        return new AgentConfig { LoadedPath = path };
    }

    public void Save(string? path = null)
    {
        path ??= LoadedPath ?? DefaultPath;
        LoadedPath = path;
        Normalize();
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
    }

    /// <summary>Trims the server URL (no trailing slash — paths are joined),
    /// bounds the poll hold to the server's clamp, and keeps the agent name
    /// within the enrollment endpoint's expectations.</summary>
    public void Normalize()
    {
        ServerUrl = ServerUrl.Trim().TrimEnd('/');
        Token = Token.Trim();
        DeviceId = DeviceId.Trim();
        AgentName = string.IsNullOrWhiteSpace(AgentName) ? Environment.MachineName : AgentName.Trim();
        WaitSeconds = Math.Clamp(WaitSeconds, 1, 30);
        FeedLinesBeforeCut = Math.Clamp(FeedLinesBeforeCut, 0, 40);
    }

    public bool IsEnrolled => !string.IsNullOrWhiteSpace(Token)
        && !string.IsNullOrWhiteSpace(DeviceId)
        && !string.IsNullOrWhiteSpace(ServerUrl);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };
}
