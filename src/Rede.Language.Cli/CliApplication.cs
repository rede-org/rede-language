using System.Text.Json;
using Rede.Language.Analysis;
using Rede.Language.Contracts;
using Rede.Language.Export;
using Rede.Language.Ir;
using Rede.Language.Cli.Server;

namespace Rede.Language.Cli;

/// <summary>
/// Command dispatch for <c>rede-lang</c>. The CLI holds no language logic: it reads inputs, calls
/// <see cref="RedeAnalyzer"/>, and formats results. Commands, options, output shapes and exit codes are a contract.
/// </summary>
public static class CliApplication
{
    private const string FormatText = "text";
    private const string FormatJson = "json";

    public static async Task<int> RunAsync(string[] args, CliEnvironment environment)
    {
        try
        {
            if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
            {
                environment.Out.Write(HelpText);
                return args.Length == 0 ? ExitCodes.UsageError : ExitCodes.Success;
            }

            var rest = args.Skip(1);
            return args[0] switch
            {
                "version" or "--version" => Version(rest, environment),
                "check" => Analyze(rest, environment, includeIr: false),
                "analyze" => Analyze(rest, environment, includeIr: true),
                "server" => await ServerAsync(rest, environment),
                _ => throw new CliUsageException($"Unknown command '{args[0]}'. Run 'rede-lang help' for usage."),
            };
        }
        catch (CliUsageException ex)
        {
            environment.Error.WriteLine($"error: {ex.Message}");
            return ExitCodes.UsageError;
        }
        catch (Exception ex)
        {
            environment.Error.WriteLine($"internal error: {ex}");
            return ExitCodes.InternalError;
        }
    }

    private static int Version(IEnumerable<string> args, CliEnvironment environment)
    {
        var parsed = ParsedArguments.Parse(args, [], ["--json"]);
        RejectPositionals(parsed);

        var info = ToolInfo.Create();
        if (parsed.HasFlag("--json"))
        {
            environment.Out.WriteLine(JsonSerializer.Serialize(info, RedeJson.Indented.ToolInfoDto));
        }
        else
        {
            environment.Out.WriteLine($"rede-lang {info.ToolVersion}{(info.Commit is { } commit ? $" ({commit[..Math.Min(7, commit.Length)]})" : "")}");
            environment.Out.WriteLine($"  language versions: {string.Join(", ", info.LanguageVersions)} (default {info.DefaultLanguageVersion})");
            environment.Out.WriteLine($"  protocol versions: {string.Join(", ", info.ProtocolVersions)}");
            environment.Out.WriteLine($"  IR version: {info.IrVersion}");
            environment.Out.WriteLine($"  capability package version: {info.CapabilityPackageVersion}");
            environment.Out.WriteLine($"  project manifest version: {info.ProjectManifestVersion}");
        }

        return ExitCodes.Success;
    }

    private static int Analyze(IEnumerable<string> args, CliEnvironment environment, bool includeIr)
    {
        string[] valueOptions = includeIr
            ? ["--project", "--capability", "--lang-version", "--format", "--emit-ir"]
            : ["--project", "--capability", "--lang-version", "--format"];
        var parsed = ParsedArguments.Parse(args, valueOptions, []);

        var format = parsed.GetValue("--format") ?? FormatText;
        if (format is not FormatText and not FormatJson)
        {
            throw new CliUsageException($"Unknown --format '{format}'; expected '{FormatText}' or '{FormatJson}'.");
        }

        var input = InputLoader.Load(
            new InputRequest(parsed.GetValue("--project"), parsed.Positionals, parsed.GetValues("--capability"), parsed.GetValue("--lang-version")),
            environment);

        var result = RedeAnalyzer.Analyze(input);

        // Written before anything is printed, so a path that can't be written isn't reported after a success line.
        if (parsed.GetValue("--emit-ir") is { } irPath)
        {
            WriteIr(irPath, result.Program, environment);
        }

        if (format == FormatJson)
        {
            var dto = ContractMapper.ToDto(result, includeIr);
            environment.Out.WriteLine(JsonSerializer.Serialize(dto, RedeJson.Indented.AnalyzeResultDto));
        }
        else
        {
            foreach (var diagnostic in result.Diagnostics)
            {
                environment.Out.WriteLine(diagnostic.ToString());
            }

            if (includeIr)
            {
                environment.Out.Write(IrPrinter.Print(result.Program));
            }

            var errors = result.Diagnostics.Count(d => d.IsError);
            var warnings = result.Diagnostics.Count(d => d.Severity == Diagnostics.DiagnosticSeverity.Warning);
            environment.Out.WriteLine($"{errors} error(s), {warnings} warning(s)");
        }

        return result.HasErrors ? ExitCodes.AnalysisErrors : ExitCodes.Success;
    }

    /// <summary>Writes the IR as JSON, creating the folder if needed. A path that can't be written is an input error.</summary>
    private static void WriteIr(string irPath, IrProgram program, CliEnvironment environment)
    {
        var json = JsonSerializer.Serialize(ContractMapper.ToDto(program), RedeJson.Indented.IrProgramDto);
        try
        {
            var path = Path.GetFullPath(environment.ResolvePath(irPath));
            if (Path.GetDirectoryName(path) is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, json);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new CliUsageException($"can't write the IR to '{irPath}': {ex.Message}");
        }
    }

    private static async Task<int> ServerAsync(IEnumerable<string> args, CliEnvironment environment)
    {
        var parsed = ParsedArguments.Parse(args, [], ["--stdio"]);
        RejectPositionals(parsed);
        if (!parsed.HasFlag("--stdio"))
        {
            throw new CliUsageException("The server currently supports only the stdio transport; pass --stdio.");
        }

        await using var input = environment.OpenStandardInput();
        await using var output = environment.OpenStandardOutput();
        var server = new LanguageServer(input, output, environment.Error);
        return await server.RunAsync(CancellationToken.None);
    }

    private static void RejectPositionals(ParsedArguments parsed)
    {
        if (parsed.Positionals.Count > 0)
        {
            throw new CliUsageException($"Unexpected argument '{parsed.Positionals[0]}'.");
        }
    }

    private const string HelpText = """
        rede-lang: Rede language analysis tool

        Usage:
          rede-lang version [--json]
              Print the tool version and supported language, protocol, IR and schema versions.

          rede-lang check   [files...] [--project <path>] [--capability <package directory>]...
                            [--lang-version <x.y.z|latest>] [--format text|json]
              Analyze and report diagnostics only.

          rede-lang analyze [same options as check] [--emit-ir <out.json>]
              Analyze and print diagnostics plus the analyzed program (IR).

          rede-lang server --stdio
              Run a long-lived JSON-RPC server over stdin/stdout (LSP-style framing).

        Inputs:
          With no files and no --project, rede.project.json in the current directory is used.
          --project accepts a manifest file or a directory containing rede.project.json.
          Capabilities are normally imported and resolved by the host, such as an editor. Standalone, this tool reads
          local package directories only: a directory with rede.capability.json and Rede declaration files,
          given by a manifest entry's "path" or by --capability.

        Exit codes:
          0 success, 1 analysis errors, 2 usage or input error, 3 internal error.

        """;
}
