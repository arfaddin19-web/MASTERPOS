using System.Reflection;

namespace MasterPOS.Api;

/// <summary>The API's informational version — the assembly's
/// <c>AssemblyInformationalVersion</c> with any '+sha' build-metadata
/// suffix stripped. Shared by <c>/api/app-info/version</c> and
/// <c>/api/health</c> so the two can never report different builds: a
/// version in the health body is how the "orphan API" incident class from
/// AGENTS.md (a stale process answering behind a proxy) gets caught from
/// the outside.</summary>
internal static class ApiVersion
{
    public static string Current()
    {
        var assembly = typeof(ApiVersion).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return (informational ?? assembly.GetName().Version?.ToString() ?? "unknown").Split('+')[0];
    }
}
