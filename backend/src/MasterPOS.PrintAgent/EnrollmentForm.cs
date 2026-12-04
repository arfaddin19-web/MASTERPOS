using MasterPOS.PrintAgent.Core;

namespace MasterPOS.PrintAgent;

/// <summary>
/// First-run (and re-enrollment) wizard — protocol §10.5. Three fields, one
/// button: the server URL provision.ps1 pre-writes, the one-time code an
/// Admin minted, and the agent's label. On success the token lands in
/// agentsettings.json and the tray starts the loop; on failure the SERVER's
/// message is shown verbatim (it is written for humans — "Invalid or
/// expired enrollment code.", "Cannot reach the server.", …).
/// </summary>
internal sealed class EnrollmentForm : Form
{
    private readonly TextBox _serverUrl;
    private readonly TextBox _code;
    private readonly TextBox _name;
    private readonly Button _enroll;
    private readonly Label _message;

    /// <summary>The config as updated by a successful enrollment (token +
    /// device id + URL persisted). The caller adopts it on DialogResult.OK.</summary>
    public AgentConfig Config { get; }

    public EnrollmentForm(AgentConfig config)
    {
        Config = config;

        Text = "MasterPOS Print Agent — Enrollment";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        var grid = new TableLayoutPanel
        {
            ColumnCount = 2,
            Padding = new Padding(12),
            AutoSize = true,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _serverUrl = new TextBox { Width = 320, Text = config.ServerUrl };
        _code = new TextBox { Width = 320 };
        _name = new TextBox { Width = 320, Text = config.AgentName };
        _message = new Label { AutoSize = true, ForeColor = Color.Firebrick, Padding = new Padding(0, 6, 0, 0) };
        _enroll = new Button { Text = "Enroll", AutoSize = true };
        _enroll.Click += async (_, _) => await EnrollAsync();

        grid.Controls.Add(new Label { Text = "Server:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, 0, 0);
        grid.Controls.Add(_serverUrl, 1, 0);
        grid.Controls.Add(new Label { Text = "Enrollment code:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, 0, 1);
        grid.Controls.Add(_code, 1, 1);
        grid.Controls.Add(new Label { Text = "Agent name:", AutoSize = true, Padding = new Padding(0, 6, 0, 0) }, 0, 2);
        grid.Controls.Add(_name, 1, 2);
        grid.Controls.Add(_message, 1, 3);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            Padding = new Padding(12, 0, 12, 12),
            AutoSize = true,
        };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(_enroll);

        Controls.Add(grid);
        Controls.Add(buttons);
        AcceptButton = _enroll;
        CancelButton = cancel;
        _code.Focus();
    }

    private async Task EnrollAsync()
    {
        _message.Text = string.Empty;
        _enroll.Enabled = false;
        try
        {
            Config.ServerUrl = _serverUrl.Text;
            Config.AgentName = _name.Text;
            if (string.IsNullOrWhiteSpace(Config.DeviceId))
                Config.DeviceId = Guid.NewGuid().ToString(); // minted once, stored (§4.1)
            Config.Normalize();

            if (string.IsNullOrWhiteSpace(Config.ServerUrl))
            {
                _message.Text = "Enter the server address.";
                return;
            }
            if (string.IsNullOrWhiteSpace(_code.Text))
            {
                _message.Text = "Enter the enrollment code.";
                return;
            }

            // Token may still hold a REVOKED credential from a previous
            // enrollment: build a clean anonymous client so the exchange
            // goes out with no stale Authorization header at all.
            var anonymous = new AgentConfig
            {
                ServerUrl = Config.ServerUrl,
                Token = string.Empty,
                DeviceId = Config.DeviceId,
                AgentName = Config.AgentName,
                WaitSeconds = Config.WaitSeconds,
            };
            var api = new PrintAgentApiClient(anonymous);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var result = await api.EnrollAsync(_code.Text.Trim(), Config.AgentName, timeout.Token);

            if (!result.Ok || result.Value is null)
            {
                _message.Text = result.Outcome == ApiOutcome.Network
                    ? $"Cannot reach the server at {Config.ServerUrl}."
                    : result.Message ?? "Enrollment failed.";
                return;
            }

            Config.Token = result.Value.Token;
            Config.Save(); // URL + name + device id + token, one write
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _message.Text = ex.Message;
        }
        finally
        {
            _enroll.Enabled = true;
        }
    }
}
