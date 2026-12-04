namespace MasterPOS.Api.Printing;

/// <summary>
/// The effective print-queue drain mode, computed ONCE in Program.cs from
/// `PrintJobs:Mode` with `Deployment:Mode=Cloud` as a hard override to
/// CloudRelay (a cloud process must never winspool — protocol §8). Registered
/// as a singleton so the controller's 409 gate and the drainer's
/// registration gate can never disagree: both read this same instance.
/// </summary>
public sealed record PrintQueueMode(string Value)
{
    public const string LocalQueue = "LocalQueue";
    public const string CloudRelay = "CloudRelay";

    public bool IsLocalQueue => Value == LocalQueue;

    /// <summary>Parses the configured value with the protocol §8 rules:
    /// missing → default (Cloud ⇒ CloudRelay, else LocalQueue); anything
    /// outside the two names → boot failure (a typo'd mode that silently
    /// drained (or stopped draining) a production queue is exactly the kind
    /// of quiet break this switch exists to prevent).</summary>
    public static PrintQueueMode Resolve(string? configured, string deploymentMode)
    {
        if (string.Equals(deploymentMode, "Cloud", StringComparison.OrdinalIgnoreCase))
            return new PrintQueueMode(CloudRelay);

        var value = string.IsNullOrWhiteSpace(configured) ? LocalQueue : configured.Trim();
        if (value != LocalQueue && value != CloudRelay)
            throw new InvalidOperationException(
                $"PrintJobs:Mode must be '{LocalQueue}' or '{CloudRelay}' (was '{value}'). " +
                "LocalQueue drains in-process (today's behaviour); CloudRelay waits for a print agent.");
        return new PrintQueueMode(value);
    }
}
