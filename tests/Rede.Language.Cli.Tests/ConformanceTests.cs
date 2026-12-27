using System.Text.Json;

namespace Rede.Language.Cli.Tests;

/// <summary>
/// Runs every conformance case under <c>tests/conformance/</c> (see the README there).
/// Each case is a Rede project; its <c>rede-lang analyze</c> output must equal <c>expected.txt</c>.
/// Pending cases are reported as skipped. Set REDE_UPDATE_EXPECTED=1 to (re)write expected.txt for
/// active cases from the current output, then review the diff.
/// </summary>
public class ConformanceTests
{
    private const string UpdateVariable = "REDE_UPDATE_EXPECTED";

    public static string ConformanceDirectory { get; } = Path.Combine(FindRepositoryRoot(), "tests", "conformance");

    public static TheoryData<string> Cases()
    {
        var data = new TheoryData<string>();
        foreach (var directory in Directory.EnumerateDirectories(ConformanceDirectory).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(directory);
            if (!name.StartsWith('_'))
            {
                data.Add(name);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Case(string name)
    {
        var directory = Path.Combine(ConformanceDirectory, name);
        var settings = ReadSettings(directory);
        if (settings.Status == "pending")
        {
            Assert.Skip($"Pending: {settings.Description}");
        }

        Assert.True(settings.Status == "active", $"{name}/conformance.json: status must be \"pending\" or \"active\".");

        var output = new StringWriter();
        var error = new StringWriter();
        var environment = new CliEnvironment(output, error, directory, () => Stream.Null, () => Stream.Null);
        await CliApplication.RunAsync(["analyze"], environment);

        Assert.Equal(string.Empty, error.ToString());
        var actual = Normalize(output.ToString());
        var expectedPath = Path.Combine(directory, "expected.txt");

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            await File.WriteAllTextAsync(expectedPath, actual, TestContext.Current.CancellationToken);
            return;
        }

        Assert.True(
            File.Exists(expectedPath),
            $"{name} has no expected.txt. Run the tests with {UpdateVariable}=1 to create it from the current output, then review it.\nCurrent output:\n{actual}");

        var expected = Normalize(await File.ReadAllTextAsync(expectedPath, TestContext.Current.CancellationToken));
        Assert.Equal(expected, actual);
    }

    private static string Normalize(string text) => text.ReplaceLineEndings("\n");

    private sealed record Settings(string Status, string Description);

    private static Settings ReadSettings(string directory)
    {
        var path = Path.Combine(directory, "conformance.json");
        Assert.True(File.Exists(path), $"Missing {path}.");
        using var document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip });
        var root = document.RootElement;
        return new Settings(
            root.TryGetProperty("status", out var status) ? status.GetString() ?? "" : "",
            root.TryGetProperty("description", out var description) ? description.GetString() ?? "" : "");
    }

    internal static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Rede.Language.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root (Rede.Language.slnx).");
    }
}
