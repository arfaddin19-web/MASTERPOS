using System.Reflection;

namespace MasterPOS.PrintAgent.Core;

/// <summary>The agent's build string — sent on enrollment and every poll
/// (heartbeat), shown in the admin's status view. Strips any '+sha' build
/// metadata so the same assembly always reports the same value.</summary>
public static class AgentVersion
{
    public static string Current()
    {
        var assembly = typeof(AgentVersion).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return (informational ?? assembly.GetName().Version?.ToString() ?? "unknown").Split('+')[0];
    }
}
