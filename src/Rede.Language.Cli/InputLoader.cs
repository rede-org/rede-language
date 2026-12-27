using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Rede.Language.Analysis;
using Rede.Language.Capabilities;
using Rede.Language.Contracts;
using Rede.Language.Contracts.Capabilities;
using Rede.Language.Contracts.Projects;
using Rede.Language.Contracts.Tooling;
using Rede.Language.Text;

namespace Rede.Language.Cli;

/// <summary>What the CLI was asked to analyze, gathered from a project manifest and/or command-line arguments.</summary>
internal sealed record InputRequest(
    string? ProjectPath,
    IReadOnlyList<string> SourceFiles,
    IReadOnlyList<string> CapabilityPackageDirectories,
    string? LanguageVersion);

/// <summary>
/// Reads files from disk and turns them into an <see cref="AnalysisInput"/>. All file system access for
/// analysis lives here; the library itself never touches the disk.
/// </summary>
/// <remarks>
/// Capabilities are provided by the host: they exist for a project once the host has imported them. It resolves
/// them through its own package ecosystem and sends their declarations to the server inline. The standalone
/// CLI is a stand-in host with a deliberately minimal resolver: it only reads local package directories in
/// the convenience <c>rede.capability.json</c> layout, from a manifest entry's <c>path</c> or <c>--capability</c>.
/// </remarks>
internal static class InputLoader
{
    public const string SourceExtension = ".rede";

    /// <exception cref="CliUsageException">The input is missing, malformed, or can't be read.</exception>
    public static AnalysisInput Load(InputRequest request, CliEnvironment environment)
    {
        try
        {
            return LoadInput(request, environment);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CliUsageException($"can't read the input: {ex.Message}");
        }
    }

    private static AnalysisInput LoadInput(InputRequest request, CliEnvironment environment)
    {
        var sources = new List<SourceText>();
        var capabilities = new List<CapabilityPackage>();
        string? languageVersion = null;

        var manifestPath = FindManifest(request, environment);
        if (manifestPath is not null)
        {
            var manifest = ReadJson(manifestPath, RedeJson.Indented.ProjectManifestDto, "project manifest", environment);
            var projectDirectory = Path.GetDirectoryName(manifestPath)!;

            if (manifest.SchemaVersion > ContractVersions.ProjectManifest)
            {
                throw new CliUsageException(
                    $"{environment.DisplayPath(manifestPath)} uses manifest schema version {manifest.SchemaVersion}; this tool supports version {ContractVersions.ProjectManifest}.");
            }

            if (manifest.ToolVersion is { } requested && !ToolVersionPattern.Matches(requested, ToolInfo.ToolVersion))
            {
                environment.Error.WriteLine(
                    $"warning: {environment.DisplayPath(manifestPath)} requests rede-lang {requested}, but this is rede-lang {ToolInfo.ToolVersion}.");
            }

            foreach (var source in manifest.Sources)
            {
                sources.AddRange(ReadSources(Path.GetFullPath(source, projectDirectory), environment));
            }

            foreach (var designation in manifest.Capabilities)
            {
                if (designation.Path is null)
                {
                    throw new CliUsageException(
                        $"Capability {designation.Id}@{designation.Version} has no local path. Designations are resolved by the host, such as an editor; " +
                        "for the standalone CLI, add \"path\" to the manifest entry or pass --capability <package directory>.");
                }

                var package = ReadPackage(Path.GetFullPath(designation.Path, projectDirectory), environment);
                if (package.Id != designation.Id || package.Version != designation.Version)
                {
                    throw new CliUsageException(
                        $"The package at {designation.Path} is {package.Id}@{package.Version}, but the manifest requires {designation.Id}@{designation.Version}.");
                }

                capabilities.Add(package);
            }

            languageVersion = manifest.LanguageVersion;
        }

        foreach (var file in request.SourceFiles)
        {
            sources.AddRange(ReadSources(environment.ResolvePath(file), environment));
        }

        foreach (var directory in request.CapabilityPackageDirectories)
        {
            capabilities.Add(ReadPackage(environment.ResolvePath(directory), environment));
        }

        if (sources.Count == 0 && manifestPath is null)
        {
            throw new CliUsageException(
                $"Nothing to analyze. Pass .rede files, --project <path>, or run in a directory containing {ProjectManifestDto.FileName}.");
        }

        return new AnalysisInput
        {
            Documents = sources,
            Capabilities = capabilities,
            Options = new AnalysisOptions { LanguageVersion = request.LanguageVersion ?? languageVersion },
        };
    }

    private static string? FindManifest(InputRequest request, CliEnvironment environment)
    {
        if (request.ProjectPath is { } projectPath)
        {
            var full = environment.ResolvePath(projectPath);
            if (Directory.Exists(full))
            {
                full = Path.Combine(full, ProjectManifestDto.FileName);
            }

            if (!File.Exists(full))
            {
                throw new CliUsageException($"Project manifest not found: {projectPath}");
            }

            return full;
        }

        // Only look for a manifest implicitly when no explicit sources were given.
        if (request.SourceFiles.Count == 0)
        {
            var implicitManifest = Path.Combine(environment.WorkingDirectory, ProjectManifestDto.FileName);
            return File.Exists(implicitManifest) ? implicitManifest : null;
        }

        return null;
    }

    /// <summary>Reads a capability package directory: its rede.capability.json and its Rede declaration sources.</summary>
    private static CapabilityPackage ReadPackage(string directory, CliEnvironment environment)
    {
        var metadataPath = Path.Combine(directory, CapabilityPackageManifestDto.FileName);
        var metadata = ReadJson(metadataPath, RedeJson.Indented.CapabilityPackageManifestDto, "capability package metadata", environment);

        if (metadata.SchemaVersion > ContractVersions.CapabilityPackage)
        {
            throw new CliUsageException(
                $"{environment.DisplayPath(metadataPath)} uses package schema version {metadata.SchemaVersion}; this tool supports version {ContractVersions.CapabilityPackage}.");
        }

        var documents = new List<SourceText>();
        foreach (var source in metadata.Sources)
        {
            documents.AddRange(ReadSources(Path.GetFullPath(source, directory), environment));
        }

        return new CapabilityPackage(metadata.Id, metadata.Version, documents) { LanguageVersion = metadata.LanguageVersion };
    }

    private static IEnumerable<SourceText> ReadSources(string fullPath, CliEnvironment environment)
    {
        if (Directory.Exists(fullPath))
        {
            return Directory
                .EnumerateFiles(fullPath, "*" + SourceExtension, SearchOption.AllDirectories)
                .Order(StringComparer.Ordinal)
                .Select(file => ReadSource(file, environment))
                .ToList();
        }

        return [ReadSource(fullPath, environment)];
    }

    private static SourceText ReadSource(string fullPath, CliEnvironment environment)
    {
        if (!File.Exists(fullPath))
        {
            throw new CliUsageException($"Source file not found: {environment.DisplayPath(fullPath)}");
        }

        return SourceText.From(File.ReadAllText(fullPath), environment.DisplayPath(fullPath));
    }

    private static T ReadJson<T>(string fullPath, JsonTypeInfo<T> typeInfo, string description, CliEnvironment environment)
    {
        if (!File.Exists(fullPath))
        {
            throw new CliUsageException($"The {description} was not found: {environment.DisplayPath(fullPath)}");
        }

        try
        {
            using var stream = File.OpenRead(fullPath);
            return JsonSerializer.Deserialize(stream, typeInfo)
                ?? throw new CliUsageException($"The {description} is empty: {environment.DisplayPath(fullPath)}");
        }
        catch (JsonException ex)
        {
            throw new CliUsageException($"The {description} {environment.DisplayPath(fullPath)} is invalid: {ex.Message}");
        }
    }
}
