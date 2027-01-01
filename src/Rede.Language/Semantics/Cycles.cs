namespace Rede.Language.Semantics;

/// <summary>Finds loops in what refers to what, such as records that contain each other.</summary>
internal static class Cycles
{
    /// <summary>
    /// A shortest loop for every node that is on one, without repeating nodes that were in an earlier one. Each ends with the
    /// node it starts from, which is left out at the beginning. <paramref name="next"/> has an entry for every node.
    /// </summary>
    public static IEnumerable<(T Start, List<T> Path)> Find<T>(Dictionary<T, List<T>> next)
        where T : class
    {
        next = WithoutAcyclic(next);
        var found = new HashSet<T>();
        foreach (var node in next.Keys)
        {
            if (!found.Contains(node) && FindCycle(node, next) is { } path)
            {
                found.UnionWith(path);
                yield return (node, path);
            }
        }
    }

    /// <summary>
    /// The nodes that lead to a loop and come from one. Leaving the rest out first keeps large
    /// programs fast, since almost no node is ever on a loop.
    /// </summary>
    private static Dictionary<T, List<T>> WithoutAcyclic<T>(Dictionary<T, List<T>> uses)
        where T : class
    {
        var usedBy = uses.Keys.ToDictionary(r => r, _ => new List<T>());
        foreach (var (node, used) in uses)
        {
            foreach (var other in used)
            {
                usedBy[other].Add(node);
            }
        }

        var acyclic = new HashSet<T>();
        RemoveEnds(uses, usedBy);
        RemoveEnds(usedBy, uses);
        return uses.Where(u => !acyclic.Contains(u.Key)).ToDictionary(u => u.Key, u => u.Value.Where(r => !acyclic.Contains(r)).ToList());

        // Removes each node that leads to nothing, then those that led only to it, and so on.
        void RemoveEnds(Dictionary<T, List<T>> next, Dictionary<T, List<T>> previous)
        {
            var remaining = next.Where(n => !acyclic.Contains(n.Key)).ToDictionary(n => n.Key, n => n.Value.Count(r => !acyclic.Contains(r)));
            var ends = new Queue<T>(remaining.Where(r => r.Value == 0).Select(r => r.Key));
            while (ends.TryDequeue(out var end))
            {
                acyclic.Add(end);
                foreach (var node in previous[end])
                {
                    if (remaining.ContainsKey(node) && --remaining[node] == 0)
                    {
                        ends.Enqueue(node);
                    }
                }
            }
        }
    }

    /// <summary>The shortest path from a node back to itself, ending with it; null when there is none.</summary>
    private static List<T>? FindCycle<T>(T node, Dictionary<T, List<T>> uses)
        where T : class
    {
        var cameFrom = new Dictionary<T, T>();
        var pending = new Queue<T>([node]);
        while (pending.TryDequeue(out var from))
        {
            foreach (var next in uses[from])
            {
                if (next == node)
                {
                    var path = new List<T> { node };
                    for (var step = from; step != node; step = cameFrom[step])
                    {
                        path.Add(step);
                    }

                    path.Reverse();
                    return path;
                }

                if (cameFrom.TryAdd(next, from))
                {
                    pending.Enqueue(next);
                }
            }
        }

        return null;
    }
}
