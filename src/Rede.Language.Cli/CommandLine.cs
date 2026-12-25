namespace Rede.Language.Cli;

/// <summary>
/// A minimal, dependency-free argument parser (keeps the Native AOT binary small).
/// Supports <c>--option value</c>, <c>--option=value</c>, repeated options, boolean flags and positionals.
/// </summary>
internal sealed class ParsedArguments
{
    private readonly Dictionary<string, List<string>> _values = new(StringComparer.Ordinal);
    private readonly HashSet<string> _flags = new(StringComparer.Ordinal);

    public List<string> Positionals { get; } = [];

    public bool HasFlag(string name) => _flags.Contains(name);

    public string? GetValue(string name) => _values.TryGetValue(name, out var list) ? list[^1] : null;

    public IReadOnlyList<string> GetValues(string name) => _values.TryGetValue(name, out var list) ? list : [];

    /// <param name="args">Arguments after the command name.</param>
    /// <param name="valueOptions">Options that take a value, e.g. <c>--format</c>.</param>
    /// <param name="flagOptions">Boolean options, e.g. <c>--json</c>.</param>
    public static ParsedArguments Parse(IEnumerable<string> args, IReadOnlyCollection<string> valueOptions, IReadOnlyCollection<string> flagOptions)
    {
        var result = new ParsedArguments();
        using var enumerator = args.GetEnumerator();
        while (enumerator.MoveNext())
        {
            var arg = enumerator.Current;
            if (!arg.StartsWith("--", StringComparison.Ordinal) || arg == "--")
            {
                result.Positionals.Add(arg);
                continue;
            }

            var name = arg;
            string? inlineValue = null;
            var equals = arg.IndexOf('=');
            if (equals > 0)
            {
                name = arg[..equals];
                inlineValue = arg[(equals + 1)..];
            }

            if (flagOptions.Contains(name))
            {
                if (inlineValue is not null)
                {
                    throw new CliUsageException($"Option '{name}' does not take a value.");
                }

                result._flags.Add(name);
            }
            else if (valueOptions.Contains(name))
            {
                var value = inlineValue;
                if (value is null)
                {
                    if (!enumerator.MoveNext())
                    {
                        throw new CliUsageException($"Option '{name}' requires a value.");
                    }

                    value = enumerator.Current;
                }

                if (!result._values.TryGetValue(name, out var list))
                {
                    result._values[name] = list = [];
                }

                list.Add(value);
            }
            else
            {
                throw new CliUsageException($"Unknown option '{name}'.");
            }
        }

        return result;
    }
}
