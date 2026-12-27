namespace Rede.Language.Contracts.Tooling;

/// <summary>Self-description reported by <c>rede-lang version --json</c> and the server's initialize response.</summary>
public sealed record ToolInfoDto
{
    public required string ToolVersion { get; init; }

    /// <summary>The commit the tool was built from; null when it wasn't built from a Git checkout.</summary>
    public string? Commit { get; init; }

    public required IReadOnlyList<int> ProtocolVersions { get; init; }
    public required int IrVersion { get; init; }
    public required int CapabilityPackageVersion { get; init; }
    public required int ProjectManifestVersion { get; init; }
    public required IReadOnlyList<string> LanguageVersions { get; init; }
    public required string DefaultLanguageVersion { get; init; }
}

/// <summary>
/// The release index: a static JSON document listing every published tool version and its downloads.
/// Installers read it to resolve a project's <c>toolVersion</c> and install the matching binary.
/// </summary>
public sealed record ReleaseIndexDto
{
    public int SchemaVersion { get; set; } = ContractVersions.ReleaseIndex;

    /// <summary>Releases, newest first.</summary>
    public IReadOnlyList<ReleaseDto> Releases { get; set; } = [];
}

public sealed record ReleaseDto
{
    public required string Version { get; init; }
    public required IReadOnlyList<int> ProtocolVersions { get; init; }
    public required int IrVersion { get; init; }
    public required int CapabilityPackageVersion { get; init; }
    public required int ProjectManifestVersion { get; init; }
    public required IReadOnlyList<string> LanguageVersions { get; init; }
    public required string DefaultLanguageVersion { get; init; }

    /// <summary>Downloads keyed by .NET runtime identifier, e.g. <c>win-x64</c>, <c>linux-x64</c>, <c>osx-arm64</c>.</summary>
    public required IReadOnlyDictionary<string, ReleaseAssetDto> Assets { get; init; }
}

public sealed record ReleaseAssetDto
{
    public required string Url { get; init; }

    /// <summary>Lower-case hex SHA-256 of the archive. Installers must verify it before extracting.</summary>
    public required string Sha256 { get; init; }

    /// <summary><c>zip</c> or <c>tar.gz</c>. The archive contains the <c>rede-lang</c> executable at its root.</summary>
    public required string Format { get; init; }
}

/// <summary>
/// Matches tool versions against the patterns used in project manifests:
/// exact (<c>0.1.0</c>), trailing wildcard (<c>0.1.*</c>, <c>0.*</c>) or any (<c>*</c>).
/// Build metadata (<c>+...</c>) is ignored.
/// </summary>
public static class ToolVersionPattern
{
    public static bool Matches(string pattern, string version)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(version);

        pattern = pattern.Trim();
        version = StripBuildMetadata(version.Trim());

        if (pattern == "*")
        {
            return true;
        }

        if (pattern.EndsWith(".*", StringComparison.Ordinal))
        {
            var prefix = pattern[..^1]; // keep the trailing '.'
            return version.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(StripBuildMetadata(pattern), version, StringComparison.OrdinalIgnoreCase);
    }

    private static string StripBuildMetadata(string version)
    {
        var plus = version.IndexOf('+');
        return plus >= 0 ? version[..plus] : version;
    }
}
