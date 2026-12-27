namespace Rede.Language.Contracts.Capabilities;

/// <summary>
/// <c>rede.capability.json</c>: a minimal local layout for a capability package, read by the standalone CLI
/// (CI, scripts, conformance tests).
/// </summary>
/// <remarks>
/// This is a convenience, not the capability packaging format. Capabilities are provided by the host:
/// they exist for a project once the host has imported them, and their real packaging (including per-target
/// bindings) belongs to the host and its package ecosystem. All the language needs from any package is what
/// <see cref="Protocol.CapabilityPackageDto"/> carries: an opaque id, an opaque version, and Rede declaration
/// sources. Paths are relative to the package directory.
/// </remarks>
public sealed record CapabilityPackageManifestDto
{
    /// <summary>The conventional package metadata file name.</summary>
    public const string FileName = "rede.capability.json";

    public int SchemaVersion { get; set; } = ContractVersions.CapabilityPackage;

    /// <summary>The capability's identity, as defined by its package ecosystem (opaque to the language).</summary>
    public required string Id { get; init; }

    /// <summary>The capability's version, as defined by its package ecosystem (opaque to the language).</summary>
    public required string Version { get; init; }

    /// <summary>The Rede language version the declarations are written in; null means the analysis default.</summary>
    public string? LanguageVersion { get; init; }

    public string? Description { get; init; }

    /// <summary>Rede declaration files, or directories searched recursively for <c>*.rede</c> files.</summary>
    public IReadOnlyList<string> Sources { get; set; } = [];
}
