using System.Reflection;
using Rede.Language.Analysis;
using Rede.Language.Contracts;
using Rede.Language.Contracts.Tooling;

namespace Rede.Language.Cli;

/// <summary>The tool's self-description: its version and every contract version it supports.</summary>
internal static class ToolInfo
{
    private static readonly (string Version, string? Commit) Build = ReadVersion();

    public static string ToolVersion => Build.Version;

    /// <summary>The commit the tool was built from; null when it wasn't built from a Git checkout.</summary>
    public static string? Commit => Build.Commit;

    public static ToolInfoDto Create() => new()
    {
        ToolVersion = ToolVersion,
        Commit = Commit,
        ProtocolVersions = ContractVersions.SupportedProtocols,
        IrVersion = ContractVersions.Ir,
        CapabilityPackageVersion = ContractVersions.CapabilityPackage,
        ProjectManifestVersion = ContractVersions.ProjectManifest,
        LanguageVersions = [.. LanguageVersion.Supported.Select(v => v.ToString())],
        DefaultLanguageVersion = LanguageVersion.Latest.ToString(),
    };

    // The SDK puts "<version>+<commit>" in the informational version when it builds from a Git checkout.
    private static (string Version, string? Commit) ReadVersion()
    {
        var assembly = typeof(ToolInfo).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrEmpty(informational))
        {
            return (assembly.GetName().Version?.ToString(3) ?? "0.0.0", null);
        }

        var plus = informational.IndexOf('+');
        return plus >= 0 ? (informational[..plus], informational[(plus + 1)..]) : (informational, null);
    }
}
