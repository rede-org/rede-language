using System.Reflection;
using Rede.Language.Analysis;
using Rede.Language.Contracts;
using Rede.Language.Contracts.Tooling;

namespace Rede.Language.Cli;

/// <summary>The tool's self-description: its version and every contract version it supports.</summary>
internal static class ToolInfo
{
    /// <summary>The tool version (from the assembly's informational version, without build metadata).</summary>
    public static string ToolVersion { get; } = ReadToolVersion();

    public static ToolInfoDto Create() => new()
    {
        ToolVersion = ToolVersion,
        ProtocolVersions = ContractVersions.SupportedProtocols,
        IrVersion = ContractVersions.Ir,
        CapabilityPackageVersion = ContractVersions.CapabilityPackage,
        ProjectManifestVersion = ContractVersions.ProjectManifest,
        LanguageVersions = [.. LanguageVersion.Supported.Select(v => v.ToString())],
        DefaultLanguageVersion = LanguageVersion.Latest.ToString(),
    };

    private static string ReadToolVersion()
    {
        var informational = typeof(ToolInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrEmpty(informational))
        {
            return typeof(ToolInfo).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        }

        var plus = informational.IndexOf('+');
        return plus >= 0 ? informational[..plus] : informational;
    }
}
