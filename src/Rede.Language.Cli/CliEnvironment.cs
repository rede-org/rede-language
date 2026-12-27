namespace Rede.Language.Cli;

/// <summary>Process exit codes. These are part of the CLI contract; do not change their meaning.</summary>
public static class ExitCodes
{
    /// <summary>Success; analysis reported no errors.</summary>
    public const int Success = 0;

    /// <summary>Analysis completed and reported errors in the program.</summary>
    public const int AnalysisErrors = 1;

    /// <summary>Invalid command line, or an input file was missing or malformed.</summary>
    public const int UsageError = 2;

    /// <summary>An unexpected failure inside the tool (a bug).</summary>
    public const int InternalError = 3;
}

/// <summary>
/// The process environment the CLI runs in. Abstracted so tests can run commands in-process
/// with captured output and a temporary working directory.
/// </summary>
public sealed record CliEnvironment(
    TextWriter Out,
    TextWriter Error,
    string WorkingDirectory,
    Func<Stream> OpenStandardInput,
    Func<Stream> OpenStandardOutput)
{
    public static CliEnvironment FromConsole() => new(
        Console.Out,
        Console.Error,
        Environment.CurrentDirectory,
        Console.OpenStandardInput,
        Console.OpenStandardOutput);

    /// <summary>Resolves a user-supplied path against the working directory.</summary>
    public string ResolvePath(string path) => Path.GetFullPath(path, WorkingDirectory);

    /// <summary>
    /// The form of a path shown in output: relative to the working directory with '/' separators, so output is
    /// identical on every OS (conformance tests rely on this). Paths outside the working directory stay absolute.
    /// </summary>
    public string DisplayPath(string fullPath)
    {
        var relative = Path.GetRelativePath(WorkingDirectory, fullPath);
        if (Path.IsPathRooted(relative))
        {
            return fullPath;
        }

        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }
}

/// <summary>A user error: bad arguments or unreadable inputs. Reported on stderr with <see cref="ExitCodes.UsageError"/>.</summary>
public sealed class CliUsageException(string message) : Exception(message);
