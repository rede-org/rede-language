namespace Rede.Language.Contracts.Projects;

/// <summary>
/// <c>rede.project.json</c>: a minimal project description read by the standalone CLI (CI, scripts,
/// conformance tests). Paths are relative to the manifest's directory.
/// </summary>
/// <remarks>
/// A host with a project format of its own, such as a development environment, keeps that as the source of
/// truth, including which capabilities have been imported. It passes resolved inputs to the server directly
/// and does not need this file, though it may write one so the standalone CLI can analyze the same project.
/// </remarks>
public sealed record ProjectManifestDto
{
    /// <summary>The conventional manifest file name.</summary>
    public const string FileName = "rede.project.json";

    public int SchemaVersion { get; set; } = ContractVersions.ProjectManifest;

    /// <summary>Language version to analyze against, e.g. <c>0.1.0</c>, or <c>latest</c>. Defaults to latest.</summary>
    public string? LanguageVersion { get; init; }

    /// <summary>
    /// The rede-lang tool version this project requires: exact (<c>0.1.0</c>), wildcard (<c>0.1.*</c>) or <c>*</c>.
    /// A host uses it to choose which installed tool to run. See <see cref="Tooling.ToolVersionPattern"/>.
    /// </summary>
    public string? ToolVersion { get; init; }

    /// <summary>Source files, or directories searched recursively for <c>*.rede</c> files.</summary>
    public IReadOnlyList<string> Sources { get; set; } = [];

    /// <summary>
    /// The capabilities this project uses, by designation. Source code gives them aliases;
    /// the manifest only says which capability packages are part of the program.
    /// </summary>
    public IReadOnlyList<ProjectCapabilityDto> Capabilities { get; set; } = [];
}

/// <summary>
/// A capability designation: which capability, at which version. Capabilities are provided by the host:
/// resolving a designation to a package is the host's job. <see cref="Path"/> lets the standalone CLI resolve it
/// to a local package directory instead.
/// </summary>
public sealed record ProjectCapabilityDto
{
    /// <summary>Capability identity, as defined by its package ecosystem (opaque to the language).</summary>
    public required string Id { get; init; }

    /// <summary>Required capability version, as defined by its package ecosystem (opaque; compared exactly).</summary>
    public required string Version { get; init; }

    /// <summary>Optional local package directory (containing <c>rede.capability.json</c>).</summary>
    public string? Path { get; init; }
}
