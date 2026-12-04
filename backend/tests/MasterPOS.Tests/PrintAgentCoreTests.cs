using MasterPOS.PrintAgent.Core;

namespace MasterPOS.Tests;

/// <summary>
/// The agent engine's decisions, driven against a scripted API fake and a
/// recording printer sink — no printer, no network, no waiting
/// (PRINT-AGENT-PROTOCOL §13.1 "agent-side tests where feasible"). The
/// three things worth pinning here, in order of how expensive they would be
/// to get wrong in a shop:
///
///  1. a re-offered job is NEVER printed twice (the dedup branch),
///  2. fatal server answers (revoked / local-queue) actually STOP the loop
///     instead of hammering,
///  3. backoff grows and resets exactly as designed (a flapping network
///     must not turn into a 1-request-per-millisecond denial of service
///     against our own server).
///
/// The client's WIRE shapes are pinned separately against the real server
/// in PrintAgentWireTests.
/// </summary>
public class PrintAgentCoreTests
{
    // ------------------------------------------------------------ config

    [Fact]
    public void Config_missing_file_yields_working_defaults()
    {
        var path = TempPath();
        try
        {
            var config = AgentConfig.Load(path);

            Assert.False(config.IsEnrolled);
            Assert.Equal(20, config.WaitSeconds);
            Assert.Equal(6, config.FeedLinesBeforeCut);
            Assert.False(File.Exists(path)); // load never creates anything
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Config_round_trips_and_normalizes()
    {
        var path = TempPath();
        try
        {
            var config = new AgentConfig
            {
                ServerUrl = "  http://pos.local:5285/  ",
                Token = " tok ",
                DeviceId = Guid.NewGuid().ToString(),
                AgentName = " Counter PC ",
                WaitSeconds = 99,          // above the server's 30 s clamp
                FeedLinesBeforeCut = 999,  // above the ESC/POS sane range
            };
            config.Save(path);

            var loaded = AgentConfig.Load(path);
            Assert.Equal("http://pos.local:5285", loaded.ServerUrl); // trimmed, no trailing slash
            Assert.Equal("tok", loaded.Token);
            Assert.Equal("Counter PC", loaded.AgentName);
            Assert.Equal(30, loaded.WaitSeconds);
            Assert.Equal(40, loaded.FeedLinesBeforeCut);
            Assert.True(loaded.IsEnrolled);
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Config_corrupt_file_falls_back_to_defaults_instead_of_throwing()
    {
        var path = TempPath();
        try
        {
            File.WriteAllText(path, "{ this is not json");
            var config = AgentConfig.Load(path);

            // The wizard can always rewrite it — refusing to start over a
            // typo'd file would leave the shop with no printing and no UI.
            Assert.False(config.IsEnrolled);
            Assert.Equal(20, config.WaitSeconds);
        }
        finally { Cleanup(path); }
    }

    // ----------------------------------------------------------- dedup

    [Fact]
    public void Dedup_marks_contains_and_survives_a_restart()
    {
        var path = TempPath();
        try
        {
            var id = Guid.NewGuid();
            var store = new DedupStore(path);
            Assert.False(store.Contains(id));
            store.MarkCompleted(id);
            Assert.True(store.Contains(id));

            // The whole point of the file: a NEW process (agent restart
            // after a crash between print and ack) must still know.
            var restarted = new DedupStore(path);
            Assert.True(restarted.Contains(id));
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Dedup_is_bounded_to_the_last_500_ids()
    {
        var path = TempPath();
        try
        {
            var store = new DedupStore(path);
            var ids = new List<Guid>();
            for (var i = 0; i < DedupStore.MaxEntries + 20; i++)
            {
                var id = Guid.NewGuid();
                ids.Add(id);
                store.MarkCompleted(id);
            }

            var restarted = new DedupStore(path);
            Assert.True(restarted.Contains(ids[^1]), "newest id must survive");
            Assert.False(restarted.Contains(ids[0]), "oldest ids must age out");
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public void Dedup_survives_a_corrupt_line_in_the_file()
    {
        var path = TempPath();
        try
        {
            var id = Guid.NewGuid();
            File.WriteAllText(path, $"garbage-not-a-guid{Environment.NewLine}{id}{Environment.NewLine}");
            var store = new DedupStore(path);

            Assert.True(store.Contains(id));
            Assert.False(store.Contains(Guid.NewGuid()));
        }
        finally { Cleanup(path); }
    }

    // ---------------------------------------------------------- engine

    [Fact]
    public async Task Engine_prints_a_leased_job_once_and_acks_success()
    {
        var job = NewJob(printer: "Kitchen-KOT", text: "SLIP-1");
        var api = new FakeApi();
        api.EnqueuePoll(PollResult.Ok(job));
        api.EnqueuePoll(PollResult.Ok()); // nothing further
        var sink = new RecordingSink();

        // AckTells completes when the ENGINE acks — awaiting it is what
        // makes this deterministic (no sleeps, no pre-set signal: a pre-set
        // one would cancel the engine before it ever printed).
        await RunUntilAsync(api, sink, api.AckTells.Task);

        var printed = Assert.Single(sink.Prints);
        Assert.Equal("Kitchen-KOT", printed.Printer);
        Assert.Equal("SLIP-1", printed.Text);
        var ack = Assert.Single(api.Acks);
        Assert.Equal((job.Id, "Success"), ack);
    }

    [Fact]
    public async Task Engine_never_reprints_a_job_it_already_has_in_dedup()
    {
        // The crash-between-print-and-ack scenario (§6.4): the job comes
        // back around after the lease expires, but this box already
        // spooled it — the ONLY acceptable behaviour is "ack Success,
        // print nothing".
        var job = NewJob(printer: "Receipt", text: "SLIP-DUP");
        var path = TempPath();
        var store = new DedupStore(path);
        store.MarkCompleted(job.Id);

        var api = new FakeApi();
        api.EnqueuePoll(PollResult.Ok(job)); // server re-offers it
        api.EnqueuePoll(PollResult.Ok());
        var sink = new RecordingSink();

        try
        {
            await RunUntilAsync(api, sink, api.AckTells.Task, dedup: store);

            Assert.Empty(sink.Prints);            // NOT printed again
            var ack = Assert.Single(api.Acks);
            Assert.Equal((job.Id, "Success"), ack); // ...but resolved
        }
        finally { Cleanup(path); }
    }

    [Fact]
    public async Task Revoked_and_localqueue_answers_stop_the_loop()
    {
        // Revoked: the kill switch must actually stop the machine (§4.4).
        var revokedApi = new FakeApi();
        revokedApi.EnqueuePoll(PollResult.Fail(ApiOutcome.Revoked, "Agent is revoked."));
        var revokedStatus = await RunToCompletionAsync(revokedApi, new RecordingSink());
        Assert.Equal(AgentState.Revoked, revokedStatus.State);
        Assert.Equal(1, revokedApi.PollCount); // no hammering after death

        // LocalQueue: an agent must never race the in-process drainer (§8).
        var localApi = new FakeApi();
        localApi.EnqueuePoll(PollResult.Fail(ApiOutcome.LocalQueueConflict, "LocalQueue"));
        var localStatus = await RunToCompletionAsync(localApi, new RecordingSink());
        Assert.Equal(AgentState.LocalQueue, localStatus.State);
        Assert.Equal(1, localApi.PollCount);
    }

    [Fact]
    public async Task Network_failures_back_off_exponentially_and_reset_on_success()
    {
        var api = new FakeApi();
        api.EnqueuePoll(PollResult.Fail(ApiOutcome.Network, "down"));
        api.EnqueuePoll(PollResult.Fail(ApiOutcome.Network, "down"));
        api.EnqueuePoll(PollResult.Ok());
        api.EnqueuePoll(PollResult.Ok());
        // StallTells fires when the script is exhausted (FakeApi) — i.e.
        // after the recovery poll has been served.

        var delays = new List<TimeSpan>();
        var sink = new RecordingSink();
        var config = Config();
        var engine = new AgentEngine(
            api, config, sink, new DedupStore(TempPath()),
            printers: () => Array.Empty<string>(),
            status: _ => { },
            delay: (span, _) => { delays.Add(span); return Task.CompletedTask; });

        // Off-thread for the same inline-loop reason as RunUntilAsync: the
        // fake completes synchronously, so RunAsync would otherwise spin on
        // this thread and this await would never be reached.
        await Task.Run(() => engine.RunAsync(StallToken(api.StallTells.Task)))
            .WaitAsync(TimeSpan.FromSeconds(10));

        // 1 s → 2 s growth while failing; the successful poll resets the
        // ladder (the next failure would start at 1 s again).
        Assert.Equal(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2) }, delays);
        Assert.Equal(AgentState.Stopped, engine.Current.State);
    }

    [Fact]
    public async Task Empty_printer_job_routes_to_the_agents_configured_default()
    {
        var job = NewJob(printer: "", text: "SLIP-DEFAULT");
        var api = new FakeApi();
        api.EnqueuePoll(PollResult.Ok(job));
        api.EnqueuePoll(PollResult.Ok());
        var sink = new RecordingSink();
        var config = Config();
        config.DefaultPrinter = "Front Desk";

        await RunUntilAsync(api, sink, api.AckTells.Task, config: config);

        var printed = Assert.Single(sink.Prints);
        Assert.Equal("Front Desk", printed.Printer);
    }

    // ---------------------------------------------------------- helpers

    private static AgentConfig Config() => new()
    {
        ServerUrl = "http://localhost",
        Token = "t",
        DeviceId = Guid.NewGuid().ToString(),
        WaitSeconds = 1, // clamped low; the fake never actually holds
    };

    private static PollJob NewJob(string printer, string text) => new(
        Guid.NewGuid(), printer, "Doc", text, null, 1, true,
        DateTime.UtcNow, DateTime.UtcNow.AddMinutes(2));

    private static async Task RunUntilAsync(
        FakeApi api, RecordingSink sink, Task signal,
        DedupStore? dedup = null, AgentConfig? config = null)
    {
        var engine = new AgentEngine(
            api, config ?? Config(), sink, dedup ?? new DedupStore(TempPath()),
            printers: () => Array.Empty<string>(),
            status: _ => { },
            delay: (_, _) => Task.CompletedTask);

        using var cts = new CancellationTokenSource();
        // Task.Run is NOT optional: the fake API and the injected delay
        // complete synchronously, so engine.RunAsync would run its whole
        // loop inline on THIS thread and never hand back its task — the
        // test would spin forever before ever reaching its own await
        // bounds (exactly the hang --blame-hang caught). The production
        // shell also runs the engine on a background task, so this mirrors
        // real usage.
        var run = Task.Run(() => engine.RunAsync(cts.Token));
        await signal.WaitAsync(TimeSpan.FromSeconds(10));
        cts.Cancel();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static async Task<AgentStatus> RunToCompletionAsync(FakeApi api, RecordingSink sink)
    {
        var engine = new AgentEngine(
            api, Config(), sink, new DedupStore(TempPath()),
            printers: () => Array.Empty<string>(),
            status: _ => { },
            delay: (_, _) => Task.CompletedTask);

        // Same inline-loop hazard as RunUntilAsync — offload before awaiting.
        await Task.Run(() => engine.RunAsync(CancellationToken.None))
            .WaitAsync(TimeSpan.FromSeconds(10));
        return engine.Current;
    }

    /// <summary>A token cancelled the moment the stall signal fires — lets a
    /// test stop the loop deterministically instead of sleeping.</summary>
    private static CancellationToken StallToken(Task stall)
    {
        var cts = new CancellationTokenSource();
        _ = stall.ContinueWith(_ => cts.Cancel(), TaskScheduler.Default);
        return cts.Token;
    }

    private static string TempPath() => Path.Combine(
        Path.GetTempPath(), $"masterpos-dedup-{Guid.NewGuid():N}.txt");

    private static void Cleanup(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { }
    }

    // ------------------------------------------------------ test doubles

    private static class PollResult
    {
        public static ApiResult<IReadOnlyList<PollJob>> Ok(params PollJob[] jobs) =>
            new(ApiOutcome.Ok, jobs, null, 200);

        public static ApiResult<IReadOnlyList<PollJob>> Fail(ApiOutcome outcome, string message) =>
            new(outcome, null, message, null);
    }

    /// <summary>Scripted server: polls dequeue in order (the last scripted
    /// answer repeats, so "empty forever" is one line); acks are recorded
    /// and any test can await <see cref="AckTells"/> to know one landed.</summary>
    private sealed class FakeApi : IPrintAgentApi
    {
        private readonly Queue<ApiResult<IReadOnlyList<PollJob>>> _polls = new();
        public int PollCount { get; private set; }
        public List<(Guid JobId, string Outcome)> Acks { get; } = [];
        public TaskCompletionSource AckTells { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource StallTells { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void EnqueuePoll(ApiResult<IReadOnlyList<PollJob>> result) => _polls.Enqueue(result);

        public Task<ApiResult<IReadOnlyList<PollJob>>> PollAsync(
            IReadOnlyList<string> printers, int waitSeconds, string version, CancellationToken ct)
        {
            PollCount++;
            var result = _polls.Count > 0 ? _polls.Dequeue() : PollResult.Ok();
            if (_polls.Count == 0)
                // Script exhausted: release any test waiting on StallTells
                // to cancel the loop (tests that don't await it are
                // cancelled via their own signal instead).
                StallTells.TrySetResult();
            if (PollCount > 500)
                StallTells.TrySetResult(); // belt: no test can spin forever
            return Task.FromResult(result);
        }

        public Task<ApiResult<bool>> AckAsync(Guid jobId, string outcome, string? error, CancellationToken ct)
        {
            Acks.Add((jobId, outcome));
            AckTells.TrySetResult();
            return Task.FromResult(new ApiResult<bool>(ApiOutcome.Ok, true, null, 200));
        }

        public Task<ApiResult<EnrollResult>> EnrollAsync(string code, string name, CancellationToken ct)
            => throw new NotSupportedException();
    }

    private sealed class RecordingSink : IPrintSink
    {
        public List<(string Printer, string Text)> Prints { get; } = [];

        public void Print(string printer, string docName, string text, string? qrPayload,
            int copies, bool cut, byte[] buzzerBytes, int feedLinesBeforeCut)
        {
            lock (Prints) Prints.Add((printer, text));
        }
    }
}
