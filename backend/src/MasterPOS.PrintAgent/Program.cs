using MasterPOS.PrintAgent.Core;

namespace MasterPOS.PrintAgent;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Optional `--config <path>` (also `-c`): a second agent instance
        // on the SAME machine — the two-agents-one-printer QA scenario
        // (PRINT-AGENT-PROTOCOL §13) or two shops' agents on one box —
        // needs its own config/dedup file; the default stays the
        // machine-wide ProgramData path.
        var configPath = AgentConfig.DefaultPath;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] is "--config" or "-c")
                configPath = args[i + 1];
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApplicationContext(configPath));
    }
}
