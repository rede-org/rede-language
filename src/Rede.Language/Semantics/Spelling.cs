namespace Rede.Language.Semantics;

/// <summary>Finds the name that was probably meant, for messages about one that doesn't exist.</summary>
internal static class Spelling
{
    /// <summary><c>; did you mean 'X'?</c>, with the closest of <paramref name="candidates"/>, or only a period if none is close.</summary>
    public static string Hint(string written, IEnumerable<string> candidates)
    {
        string? closest = null;
        var least = Math.Max(1, written.Length / 4) + 1;
        foreach (var candidate in candidates.Order(StringComparer.Ordinal))
        {
            if (Math.Abs(candidate.Length - written.Length) < least && Distance(written, candidate) is var distance && distance < least)
            {
                (closest, least) = (candidate, distance);
            }
        }

        return closest is null ? "." : $"; did you mean '{closest}'?";
    }

    /// <summary>How many characters to add, remove or replace to get from one to the other. Case counts less than a character.</summary>
    private static int Distance(string from, string to)
    {
        from = from.ToUpperInvariant();
        to = to.ToUpperInvariant();
        var previous = Enumerable.Range(0, to.Length + 1).ToArray();
        for (var i = 1; i <= from.Length; i++)
        {
            var current = new int[to.Length + 1];
            current[0] = i;
            for (var j = 1; j <= to.Length; j++)
            {
                var replaced = previous[j - 1] + (from[i - 1] == to[j - 1] ? 0 : 1);
                current[j] = Math.Min(replaced, Math.Min(previous[j], current[j - 1]) + 1);
            }

            previous = current;
        }

        return previous[^1];
    }
}
