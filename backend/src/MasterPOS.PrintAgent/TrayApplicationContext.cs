using MasterPOS.PrintAgent.Core;

namespace MasterPOS.PrintAgent;

/// <summary>
/// The tray: owns the engine's lifetime and renders its status
/// (PRINT-AGENT-PROTOCOL §10.5). Status flows the OTHER way from callbacks
/// — a 1 s UI-thread timer PULLS <see cref="AgentEngine.Current"/>, so
/// background poll/printer threads never touch WinForms (no cross-thread
/// marshalling to get wrong), and the menu always shows the live state
/// even if it was opened for the first time an hour after start.
/// </summary>
internal sealed class TrayApplicationContext : ApplicationContext
{
    private const int MaxText = 60; // NotifyIcon.Text hard-limits at 63

    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _enrollItem;
    private readonly System.Windows.Forms.Timer _ticker;
    private readonly string? _configPath;

    private AgentConfig _config;
    private AgentEngine? _engine;
    private CancellationTokenSource? _cts;
    private Task? _engineTask;
    private AgentState _lastShown = AgentState.Stopped;
    private bool _exiting;

    public TrayApplicationContext(string? configPath = null)
    {
        _configPath = configPath;
        _config = AgentConfig.Load(configPath);

        _statusItem = new ToolStripMenuItem("Starting…") { Enabled = false };
        _enrollItem = new ToolStripMenuItem("Enrollment…");
        _enrollItem.Click += (_, _) => ReEnroll();
        var openConfig = new ToolStripMenuItem("Open config folder", null, (_, _) => OpenConfigFolder());
        var exit = new ToolStripMenuItem("Exit", null, (_, _) => ExitThread());

        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_enrollItem);
        menu.Items.Add(openConfig);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exit);

        _icon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "MasterPOS Print Agent",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => ShowStatusDialog();

        _ticker = new System.Windows.Forms.Timer { Interval = 1000 };
        _ticker.Tick += (_, _) => PullStatus();
        _ticker.Start();

        // First run: no token yet → the wizard IS the start button. Cancel
        // leaves nothing to do (no credential = no agent), so exit cleanly
        // rather than sit in the tray pretending to work.
        if (!_config.IsEnrolled && !ShowEnrollment())
        {
            ExitThread();
            return;
        }
        StartEngine();
    }

    private void StartEngine()
    {
        _cts = new CancellationTokenSource();
        var api = new PrintAgentApiClient(_config);
        var dedup = new DedupStore(_config.ResolveDedupePath());
        _engine = new AgentEngine(
            api, _config, new RawPrinterSink(), dedup,
            status: _ => { /* pulled by the UI timer */ });
        _engineTask = Task.Run(() => _engine.RunAsync(_cts.Token));
    }

    private async Task StopEngineAsync()
    {
        if (_cts is null)
            return;
        _cts.Cancel();
        try
        {
            if (_engineTask is not null)
                await Task.WhenAny(_engineTask, Task.Delay(TimeSpan.FromSeconds(3)));
        }
        catch
        {
            // The loop swallows its own faults; a stop-time race here must
            // never block Exit.
        }
        _cts.Dispose();
        _cts = null;
        _engine = null;
        _engineTask = null;
    }

    /// <summary>Menu-driven re-enrollment: what a human does after the
    /// server says Revoked (or when rotating to a new server). Stops the
    /// loop first — a revoked engine has already stopped itself, but a
    /// healthy one must not keep polling under a changing token.</summary>
    private async void ReEnroll()
    {
        await StopEngineAsync();
        if (ShowEnrollment())
            StartEngine();
        else if (!_config.IsEnrolled)
            ExitThread();
    }

    /// <summary>The wizard. Returns false only when the operator cancels
    /// without a usable credential.</summary>
    private bool ShowEnrollment()
    {
        using var form = new EnrollmentForm(_config);
        if (form.ShowDialog() != DialogResult.OK)
            return false;
        _config = form.Config;
        return _config.IsEnrolled;
    }

    /// <summary>UI-thread pull of the engine's status: updates the menu
    /// line and balloons ONCE on entering a state a human must act on
    /// (revoked / token dead / local-queue install) — those are the only
    /// moments a shop operator needs interrupting for.</summary>
    private void PullStatus()
    {
        var engine = _engine;
        if (engine is null)
            return;
        var status = engine.Current;

        var line = $"Agent: {status.State} — {status.Detail}";
        if (line.Length > MaxText)
            line = line[..MaxText];
        if (_statusItem.Text != line)
            _statusItem.Text = line;
        if (_icon.Text != line && line.Length <= MaxText)
            _icon.Text = line;

        if (status.State != _lastShown)
        {
            var previous = _lastShown;
            _lastShown = status.State;
            if (status.State is AgentState.Revoked or AgentState.NeedsReenrollment
                or AgentState.LocalQueue && previous != AgentState.Stopped)
            {
                _icon.ShowBalloonTip(10000, "MasterPOS Print Agent",
                    status.Detail, ToolTipIcon.Warning);
            }
        }
    }

    private void ShowStatusDialog()
    {
        var status = _engine?.Current ?? AgentStatus.Stopped;
        MessageBox.Show(
            $"{status.Detail}\n\nServer: {_config.ServerUrl}\nAgent: {_config.AgentName}\n" +
            $"State: {status.State}",
            "MasterPOS Print Agent",
            MessageBoxButtons.OK,
            status.State is AgentState.Connected or AgentState.Starting or AgentState.Stopped
                ? MessageBoxIcon.Information
                : MessageBoxIcon.Warning);
    }

    private void OpenConfigFolder()
    {
        var dir = Path.GetDirectoryName(AgentConfig.DefaultPath);
        if (string.IsNullOrEmpty(dir))
            return;
        Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = dir,
            UseShellExecute = true,
        });
    }

    protected override void ExitThreadCore()
    {
        if (_exiting)
        {
            base.ExitThreadCore();
            return;
        }
        _exiting = true;

        // Stop the loop BEFORE tearing down the UI it might otherwise poke,
        // then release the tray icon (leaving one behind = a ghost icon
        // until logoff).
        _cts?.Cancel();
        _ticker.Stop();
        _ticker.Dispose();
        _icon.Visible = false;
        _icon.Dispose();

        base.ExitThreadCore();
    }
}
