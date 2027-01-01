using System.Text;
using System.Text.Json;
using Rede.Language.Cli.Server;
using Rede.Language.Contracts;
using Rede.Language.Contracts.Tooling;

namespace Rede.Language.Cli.Tests;

/// <summary>Runs CLI commands in-process against a temporary project directory.</summary>
public sealed class CliTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("rede-lang-tests-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private void Write(string relativePath, string text)
    {
        var path = Path.Combine(_directory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void WriteCapabilityPackage(string directory = "console", string id = "rede.console", string version = "1.0.0")
    {
        Write($"{directory}/rede.capability.json", $$"""
            { "schemaVersion": 1, "id": "{{id}}", "version": "{{version}}", "sources": ["console.rede"] }
            """);
        Write($"{directory}/console.rede", "`capability declarations`");
    }

    private void WriteProject(string source, string toolVersion = "*", string capabilityEntry = """{ "id": "rede.console", "version": "1.0.0", "path": "console" }""")
    {
        WriteCapabilityPackage();
        Write("main.rede", source);
        Write("rede.project.json", $$"""
            {
              "schemaVersion": 1,
              "languageVersion": "0.1.0",
              "toolVersion": "{{toolVersion}}",
              "sources": ["main.rede"],
              "capabilities": [{{capabilityEntry}}]
            }
            """);
    }

    private async Task<(int ExitCode, string Out, string Error)> RunAsync(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var environment = new CliEnvironment(output, error, _directory, () => Stream.Null, () => Stream.Null);
        var exitCode = await CliApplication.RunAsync(args, environment);
        return (exitCode, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task Version_json_describes_the_tool()
    {
        var (exitCode, output, _) = await RunAsync("version", "--json");

        Assert.Equal(ExitCodes.Success, exitCode);
        var info = JsonSerializer.Deserialize(output, RedeJson.Indented.ToolInfoDto)!;
        Assert.Equal(ContractVersions.SupportedProtocols, info.ProtocolVersions);
        Assert.Equal(ContractVersions.CapabilityPackage, info.CapabilityPackageVersion);
        Assert.Equal(["0.1.0", "0.2.0", "0.3.0"], info.LanguageVersions);
        Assert.Equal("0.3.0", info.DefaultLanguageVersion);
        Assert.DoesNotContain('+', info.ToolVersion); // installers compare it with the folder the tool is installed in
    }

    [Fact]
    public async Task Version_shows_the_commit_it_was_built_from()
    {
        var (_, json, _) = await RunAsync("version", "--json");
        var (_, text, _) = await RunAsync("version");

        var info = JsonSerializer.Deserialize(json, RedeJson.Indented.ToolInfoDto)!;
        var expected = info.Commit is null ? $"rede-lang {info.ToolVersion}" : $"rede-lang {info.ToolVersion} ({info.Commit[..7]})";
        Assert.Equal(expected, text.ReplaceLineEndings("\n").Split('\n')[0]);
    }

    [Fact]
    public async Task Check_succeeds_for_a_valid_project()
    {
        WriteProject("`nothing yet`");

        var (exitCode, output, error) = await RunAsync("check");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains("0 error(s), 0 warning(s)", output);
        Assert.Equal(string.Empty, error);
    }

    [Fact]
    public async Task Check_reports_diagnostics_in_editor_format()
    {
        WriteProject(".");

        var (exitCode, output, _) = await RunAsync("check");

        Assert.Equal(ExitCodes.AnalysisErrors, exitCode);
        Assert.Contains("main.rede(1,1): error RL1002:", output);
    }

    [Fact]
    public async Task Analyze_json_includes_the_ir()
    {
        WriteProject("`nothing yet`");

        var (exitCode, output, _) = await RunAsync("analyze", "--format", "json", "--emit-ir", "out.ir.json");

        Assert.Equal(ExitCodes.Success, exitCode);
        var result = JsonSerializer.Deserialize(output, RedeJson.Indented.AnalyzeResultDto)!;
        Assert.True(result.Success);
        Assert.Equal("rede.console", Assert.Single(result.Ir!.Capabilities).Id);
        Assert.Equal(
            [("console/console.rede", "rede.console"), ("main.rede", "$app")],
            result.Ir.Documents.Select(d => (d.Path, d.Origin)));
        Assert.True(File.Exists(Path.Combine(_directory, "out.ir.json")));
    }

    [Fact]
    public async Task Emit_ir_creates_the_folder()
    {
        WriteProject("`nothing yet`");

        var (exitCode, _, error) = await RunAsync("analyze", "--emit-ir", "out/nested/program.ir.json");

        Assert.Equal((ExitCodes.Success, string.Empty), (exitCode, error));
        var json = await File.ReadAllTextAsync(Path.Combine(_directory, "out", "nested", "program.ir.json"), TestContext.Current.CancellationToken);
        Assert.True(JsonSerializer.Deserialize(json, RedeJson.Indented.IrProgramDto)!.IsComplete);
    }

    [Fact]
    public async Task Emit_ir_to_a_path_that_cannot_be_written_is_an_input_error()
    {
        WriteProject("`nothing yet`");
        Write("taken", "a file, not a folder");

        var (exitCode, output, error) = await RunAsync("analyze", "--emit-ir", "taken/program.ir.json");

        Assert.Equal((ExitCodes.UsageError, string.Empty), (exitCode, output));
        Assert.StartsWith("error: can't write the IR to 'taken/program.ir.json': ", error);
        Assert.Single(error.TrimEnd().ReplaceLineEndings("\n").Split('\n'));
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_is_an_input_error()
    {
        WriteProject("`nothing yet`");
        using var locked = new FileStream(Path.Combine(_directory, "main.rede"), FileMode.Open, FileAccess.Read, FileShare.None);

        var (exitCode, output, error) = await RunAsync("check");

        Assert.Equal((ExitCodes.UsageError, string.Empty), (exitCode, output));
        Assert.StartsWith("error: can't read the input: ", error);
    }

    [Fact]
    public async Task Explicit_files_and_packages_work_without_a_manifest()
    {
        WriteCapabilityPackage();
        Write("main.rede", "`app`");

        var (exitCode, output, _) = await RunAsync("analyze", "main.rede", "--capability", "console");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains("capability rede.console@1.0.0", output);
    }

    [Fact]
    public async Task A_capability_is_checked_by_its_own_language_version()
    {
        Write("desk/rede.capability.json", """{ "id": "acme.desk", "version": "1.0.0", "languageVersion": "0.1.0", "sources": ["desk.rede"] }""");
        Write("desk/desk.rede", "Reply to Visitor :: a String : context.");
        Write("main.rede", "Log Reply :: logs a Reply to Visitor : operation <reply>.");

        var (exitCode, _, _) = await RunAsync("check", "main.rede", "--capability", "desk", "--lang-version", "0.2.0");

        Assert.Equal(ExitCodes.Success, exitCode);
    }

    [Fact]
    public async Task Designations_must_match_the_package()
    {
        WriteProject("", capabilityEntry: """{ "id": "rede.console", "version": "2.0.0", "path": "console" }""");

        var (exitCode, _, error) = await RunAsync("check");

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("is rede.console@1.0.0, but the manifest requires rede.console@2.0.0", error);
    }

    [Fact]
    public async Task Designations_without_a_path_need_a_host()
    {
        WriteProject("", capabilityEntry: """{ "id": "rede.console", "version": "1.0.0" }""");

        var (exitCode, _, error) = await RunAsync("check");

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("has no local path", error);
    }

    [Fact]
    public async Task Warns_when_the_project_wants_another_tool_version()
    {
        WriteProject("", toolVersion: "99.*");

        var (exitCode, _, error) = await RunAsync("check");

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains("requests rede-lang 99.*", error);
    }

    [Theory]
    [InlineData("frobnicate")]
    [InlineData("check", "--nope")]
    [InlineData("check", "missing.rede")]
    [InlineData("check", "--format", "xml")]
    [InlineData("check", "--capability", "missing-package")]
    public async Task Usage_errors_exit_with_code_2(params string[] args)
    {
        var (exitCode, _, error) = await RunAsync(args);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.StartsWith("error:", error);
    }

    [Theory]
    [InlineData("1.2.3", "1.2.3", true)]
    [InlineData("1.2.*", "1.2.9", true)]
    [InlineData("1.2.*", "1.3.0", false)]
    [InlineData("*", "4.0.0", true)]
    [InlineData("1.2.3", "1.2.3+abc", true)]
    public void Tool_version_patterns(string pattern, string version, bool expected) =>
        Assert.Equal(expected, ToolVersionPattern.Matches(pattern, version));
}

public class LanguageServerTests
{
    private static byte[] Frame(params string[] messages)
    {
        var buffer = new MemoryStream();
        foreach (var message in messages)
        {
            var body = Encoding.UTF8.GetBytes(message);
            buffer.Write(Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n"));
            buffer.Write(body);
        }

        return buffer.ToArray();
    }

    private static async Task<(int ExitCode, List<JsonElement> Responses)> RunAsync(params string[] messages)
    {
        var input = new MemoryStream(Frame(messages));
        var output = new MemoryStream();
        var exitCode = await new LanguageServer(input, output, TextWriter.Null).RunAsync(TestContext.Current.CancellationToken);

        output.Position = 0;
        var reader = new MessageReader(output);
        var responses = new List<JsonElement>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken) is { } body)
        {
            responses.Add(JsonElement.Parse(body));
        }

        return (exitCode, responses);
    }

    [Fact]
    public async Task Initialize_analyze_shutdown_exit()
    {
        const string analyze = """
            {"jsonrpc":"2.0","id":2,"method":"rede/analyze","params":{
              "documents":[{"path":"main.rede","text":"`app`"}],
              "capabilities":[{"id":"rede.console","version":"1.0.0","documents":[{"path":"console/console.rede","text":"`declarations`"}]}]}}
            """;

        var (exitCode, responses) = await RunAsync(
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersions":[1,2]}}""",
            analyze,
            """{"jsonrpc":"2.0","id":3,"method":"shutdown"}""",
            """{"jsonrpc":"2.0","method":"exit"}""");

        Assert.Equal(0, exitCode);
        Assert.Equal(3, responses.Count);
        Assert.Equal(1, responses[0].GetProperty("result").GetProperty("protocolVersion").GetInt32());

        var result = responses[1].GetProperty("result").Deserialize(RedeJson.Compact.AnalyzeResultDto)!;
        Assert.True(result.Success);
        Assert.Equal("rede.console", Assert.Single(result.Ir!.Capabilities).Id);
        Assert.Equal(2, result.Ir.Documents.Count);

        Assert.Equal(JsonValueKind.Null, responses[2].GetProperty("result").ValueKind);
    }

    [Theory]
    [InlineData(""","languageVersion":"0.1.0" """, true)]
    [InlineData("", false)]
    public async Task A_client_can_give_a_capability_its_language_version(string version, bool success)
    {
        var (_, responses) = await RunAsync(
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersions":[1]}}""",
            $$$"""
            {"jsonrpc":"2.0","id":2,"method":"rede/analyze","params":{"languageVersion":"0.2.0","capabilities":[
              {"id":"acme.desk","version":"1.0.0"{{{version}}},"documents":[{"path":"desk.rede","text":"Reply to Visitor :: a String : context."}]}]}}
            """);

        Assert.Equal(success, responses[1].GetProperty("result").GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task Rejects_requests_before_initialize()
    {
        var (exitCode, responses) = await RunAsync("""{"jsonrpc":"2.0","id":1,"method":"rede/analyze","params":{}}""");

        Assert.Equal(1, exitCode); // input ended without shutdown
        Assert.Equal(-32002, Assert.Single(responses).GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Rejects_unsupported_protocol_versions()
    {
        var (_, responses) = await RunAsync("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersions":[99]}}""");

        Assert.Equal(-32001, Assert.Single(responses).GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Ignores_a_byte_order_mark_at_the_start_of_the_stream()
    {
        byte[] bom = [0xEF, 0xBB, 0xBF];
        var input = new MemoryStream([.. bom, .. Frame("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersions":[1]}}""")]);
        var output = new MemoryStream();

        await new LanguageServer(input, output, TextWriter.Null).RunAsync(TestContext.Current.CancellationToken);

        output.Position = 0;
        var body = await new MessageReader(output).ReadAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, JsonElement.Parse(body!).GetProperty("result").GetProperty("protocolVersion").GetInt32());
    }

    [Fact]
    public async Task Reports_parse_errors_with_a_null_id()
    {
        var (_, responses) = await RunAsync("{not json");

        var response = Assert.Single(responses);
        Assert.Equal(JsonValueKind.Null, response.GetProperty("id").ValueKind);
        Assert.Equal(-32700, response.GetProperty("error").GetProperty("code").GetInt32());
    }
}
