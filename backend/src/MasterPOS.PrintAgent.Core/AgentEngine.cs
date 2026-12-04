using System.Collections.Concurrent;
using MasterPOS.Printing;

namespace MasterPOS.PrintAgent.Core;

public enum AgentState
{
    /// <summary>Not running (before start / after a fatal stop).</summary>
    Stopped,

    /// <summary>First contact outstanding (enrollment or first poll).</summary>
    Starting,

    /// <summary>Polls are succeeding; work flows.</summary>
    Connected,

    /// <summary>Network/server trouble — backing off, will recover alone.</summary>
    Retrying,

    /// <summary>402: license-blocked. Keeps polling slowly (§10.5) — the
    /// state clears on its own when the site unlocks.</summary>
    Locked,

    /// <summary>401 revoked: released from Settings → Terminals. Stopped
    /// until a human re-enrolls (the kill switch must actually stop the
    /// machine, not just slow it down).</summary>
    Revoked,

    /// <summary>Token rejected for another reason (expired/unknown) —
    /// stopped until re-enrollment.</summary>
    NeedsReenrollment,

    /// <summary>409: this install drains locally. Stopped — an agent must
    /// never race the in-process drainer (§8).</summary>
    LocalQueue,
}

public sealed record AgentStatus(AgentState State, string Detail, DateTime AtUtc)
{
    public static readonly AgentStatus Stopped =
        new(AgentState.Stopped, "Not running.", DateTime.MinValue);
}

/// <summary>
/// The agent's poll loop (PRINT-AGENT-PROTOCOL §10.3) — deliberately the
/// same shape as the on-prem <c>BackgroundPrintService</c>: long-poll, then
/// dispatch each job to a per-printer <see cref="SemaphoreSlim"/> lane
/// (same printer strictly ordered, printers parallel, one dead device costs
/// only its own lane), 15 s per copy, ack per job immediately after the
/// spooler handoff.
///
/// Everything impure is injected — the HTTP client, the printer sink, the
/// printer enumeration, even the delay — so tests drive the whole loop
/// against scripted outcomes (and one integration test drives it against
/// the REAL protocol) with no printer and no waiting.
/// </summary>
public sealed class AgentEngine
{
    /// <summary>Per-copy spooler bound — identical to the drainer's, which
    /// is what makes the 120 s lease arithmetic hold (§6.2).</summary>
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LockedRetry = TimeSpan.FromSeconds(60);

    private readonly IPrintAgentApi _api;
    private readonly AgentConfig _config;
    private readonly IPrintSink _sink;
    private readonly DedupStore _dedup;
    private readonly Func<IReadOnlyList<string>> _printers;
    private readonly Action<AgentStatus> _status;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _lanes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Guid, byte> _inFlight = new();

    private long _consecutiveFailures;

    public AgentEngine(
        IPrintAgentApi api,
        AgentConfig config,
        IPrintSink sink,
        DedupStore dedup,
        Func<IReadOnlyList<string>>? printers = null,
        Action<AgentStatus>? status = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _api = api;
        _config = config;
        _sink = sink;
        _dedup = dedup;
        _printers = printers ?? DefaultPrinters;
        _status = status ?? (_ => { });
        _delay = delay ?? Task.Delay;
    }

    /// <summary>Most recent status (the tray renders this on open; the
    /// callback drives live updates).</summary>
    public AgentStatus Current { get; private set; } = AgentStatus.Stopped;

    /// <summary>Runs until cancelled or a fatal outcome (revoked / token
    /// dead / local-queue install). Transient trouble NEVER exits the loop —
    /// it backs off and tries again, because nobody is watching a shop box
    /// at 2 a.m.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        SetStatus(AgentState.Starting, "Connecting…");
        var version = AgentVersion.Current();
        var buzzer = Buzzer.Resolve(_config.BuzzerCommandHex);
        var feedLines = _config.FeedLinesBeforeCut;
        var backoff = TimeSpan.FromSeconds(1);

        while (!ct.IsCancellationRequested)
        {
            // Cancellation can surface as OCE from the delays below (the
            // client itself maps every timeout/disconnect to Network): the
            // loop must EXIT cleanly on shutdown, not fault the engine task
            // with an unobserved exception. `break` here targets the while.
            try
            {
                ApiResult<IReadOnlyList<PollJob>> poll;
                try
                {
                    poll = await _api.PollAsync(_printers(), _config.WaitSeconds, version, ct);
                }
                catch (Exception ex)
                {
                    // The loop must never die of an unexpected bug mid-shift:
                    // record, back off, continue (the tray shows the detail).
                    poll = new ApiResult<IReadOnlyList<PollJob>>(
                        ApiOutcome.Network, null, ex.Message, null);
                }

                switch (poll.Outcome)
                {
                    case ApiOutcome.Ok:
                        SetStatus(AgentState.Connected, $"{poll.Value!.Count} job(s) at {DateTime.Now:HH:mm:ss}.");
                        backoff = TimeSpan.FromSeconds(1);
                        foreach (var job in poll.Value)
                            Dispatch(job, buzzer, feedLines, version);
                        // Work flowing → poll again immediately (the lease
                        // keeps the server from re-offering what we already
                        // hold); an empty batch already held ~WaitSeconds
                        // server-side, so no extra sleep there either.
                        continue;

                    case ApiOutcome.Network:
                    case ApiOutcome.ServerError:
                        SetStatus(AgentState.Retrying, poll.Message ?? "Connection problem.");
                        await _delay(backoff, ct);
                        backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxBackoff.Ticks));
                        break;

                    case ApiOutcome.Locked:
                        // Not fatal: the license can clear while we wait.
                        SetStatus(AgentState.Locked, poll.Message ?? "Site is license-blocked.");
                        await _delay(LockedRetry, ct);
                        break;

                    case ApiOutcome.Revoked:
                        SetStatus(AgentState.Revoked, poll.Message ?? "Agent revoked by the admin.");
                        return;

                    case ApiOutcome.Unauthorized:
                        SetStatus(AgentState.NeedsReenrollment, poll.Message ?? "Agent token rejected.");
                        return;

                    case ApiOutcome.LocalQueueConflict:
                        SetStatus(AgentState.LocalQueue, poll.Message ?? "Install drains locally.");
                        return;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
        }

        SetStatus(AgentState.Stopped, "Stopped.");
    }

    /// <summary>Hands one leased job to its printer lane (fire-and-forget,
    /// exactly like the drainer): the lane gate serialises one printer,
    /// failures stay inside the task, and the ack happens per job right
    /// after the handoff so a crash mid-batch acks exactly what printed.</summary>
    private void Dispatch(PollJob job, byte[] buzzer, int feedLines, string version)
    {
        // Dedup FIRST (§10.4): a re-offered job this box already spooled is
        // acked, never printed again — that is what turns at-least-once
        // delivery into at-most-once paper. Then the in-flight guard, for
        // the window where OUR task still holds it.
        if (_dedup.Contains(job.Id))
        {
            _ = Task.Run(() => AckAsync(job.Id, "Success", null, version, CancellationToken.None));
            return;
        }
        if (!_inFlight.TryAdd(job.Id, 0))
            return;

        _ = Task.Run(() => DeliverAsync(job, buzzer, feedLines, version), CancellationToken.None);
    }

    private async Task DeliverAsync(PollJob job, byte[] buzzer, int feedLines, string version)
    {
        var printer = string.IsNullOrWhiteSpace(job.Printer)
            ? _config.DefaultPrinter   // §7.3: empty-name job → this agent's default
            : job.Printer;
        var gate = _lanes.GetOrAdd(job.Printer, _ => new SemaphoreSlim(1, 1));
        try
        {
            await gate.WaitAsync();
            try
            {
                // Timeout scales with copies — the same 15 s/copy bound the
                // drainer applies per write (and the lease assumes).
                var budget = TimeSpan.FromTicks(WriteTimeout.Ticks * Math.Max(job.Copies, 1));
                await Task.Run(() => _sink.Print(
                        printer, job.DocName, job.Text, job.QrPayload,
                        job.Copies, job.Cut, buzzer, feedLines))
                    .WaitAsync(budget);
            }
            finally
            {
                gate.Release();
            }

            // Record BEFORE the ack (§10.4): if the ack is lost and the
            // lease expires, the re-offer hits the dedup store above.
            _dedup.MarkCompleted(job.Id);
            Interlocked.Decrement(ref _consecutiveFailures);
            await AckAsync(job.Id, "Success", null, version, CancellationToken.None);
        }
        catch (Exception ex)
        {
            var streak = Interlocked.Increment(ref _consecutiveFailures);
            // One attempt per lease (same as the drainer): a failed slip is
            // re-printed from the frontend as a NEW job, not retried blind
            // here. If THIS ack is lost too, the lease expiry re-offers the
            // job (it is not in the dedup store — it never printed), so a
            // broken spooler gets exactly one more chance per lease.
            await AckAsync(job.Id, "Failed",
                $"{ex.Message} (lane streak {streak})", version, CancellationToken.None);
        }
        finally
        {
            _inFlight.TryRemove(job.Id, out _);
        }
    }

    /// <summary>Ack with bounded retries (§6.3): the agent keeps trying
    /// until one lands or the outcome makes it pointless (revoked /
    /// local-queue — the job is out of our hands either way, and the dedup
    /// store guarantees no reprint when it comes back around).</summary>
    private async Task AckAsync(Guid jobId, string outcome, string? error, string version, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            var result = await _api.AckAsync(jobId, outcome, error, ct);
            if (result.Ok)
                return;
            if (result.Outcome is ApiOutcome.Revoked or ApiOutcome.Unauthorized
                or ApiOutcome.LocalQueueConflict or ApiOutcome.Locked)
                return;
            if (attempt < 3)
                await _delay(TimeSpan.FromSeconds(2 * attempt), ct);
        }
    }

    private void SetStatus(AgentState state, string detail)
    {
        var status = new AgentStatus(state, detail, DateTime.UtcNow);
        Current = status;
        _status(status);
    }

    /// <summary>The agent's view of the machine's printers, re-read every
    /// poll (a USB printer gets plugged in mid-shift). Enumeration failure
    /// degrades to an empty list — the server still routes empty-printer
    /// jobs here, and named jobs simply wait for the printer to come back.</summary>
    private static IReadOnlyList<string> DefaultPrinters()
    {
        try
        {
            return new RawPrinter().List();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
