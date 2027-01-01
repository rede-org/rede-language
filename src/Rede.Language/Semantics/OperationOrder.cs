using Rede.Language.Diagnostics;
using Rede.Language.Text;

namespace Rede.Language.Semantics;

/// <summary>
/// G-OP-5, G-OP-6: checks the orders that operations state, once all of them are known. Only operations that can occur for the same
/// reason, such as the children of one parent, have an order, and no order may contradict the others.
/// </summary>
internal sealed class OperationOrder(DiagnosticBag diagnostics)
{
    /// <summary>One operation has its turn before another, because <paramref name="Statement"/> in <paramref name="StatedBy"/> says so.</summary>
    private sealed record Edge(OperationSymbol First, OperationSymbol Second, OperationSymbol StatedBy, SourceLocation Statement, bool IsDependence = false);

    private readonly List<OperationSymbol> _operations = [];
    private readonly Dictionary<OperationSymbol, string?> _reasons = [];
    private readonly Dictionary<OperationSymbol, OperationSymbol> _parents = [];
    private readonly Dictionary<OperationSymbol, bool> _ends = []; // true for 'before all', false for 'after all'
    private readonly HashSet<OperationSymbol> _defaults = [];
    private readonly List<Edge> _edges = [];
    private readonly Dictionary<(OperationSymbol, OperationSymbol), bool> _dependences = []; // true for 'without'

    /// <summary>Adds an operation, its parent if it has one, and what it occurs for; null if that isn't known.</summary>
    public void Add(OperationSymbol operation, OperationSymbol? parent, string? reason)
    {
        if (parent is not null)
        {
            _parents[operation] = parent;
        }

        _operations.Add(operation);
        _reasons[operation] = reason;
    }

    /// <summary><c>before all</c> or <c>after all</c>.</summary>
    public void AddEnd(OperationSymbol operation, bool isBefore, SourceLocation location)
    {
        if (!_ends.TryAdd(operation, isBefore) && _ends[operation] != isBefore)
        {
            diagnostics.Report(DiagnosticDescriptors.BothEnds, location, operation.Name);
        }
    }

    /// <summary><c>default</c>, which has its turn after all others and so can't be named by them (S-DEF-1).</summary>
    public void AddDefault(OperationSymbol operation) => _defaults.Add(operation);

    /// <summary><c>before other</c> or <c>after other</c>.</summary>
    public void Add(OperationSymbol operation, OperationSymbol other, bool isBefore, SourceLocation location) =>
        _edges.Add(isBefore ? new Edge(operation, other, operation, location) : new Edge(other, operation, operation, location));

    /// <summary><c>with other</c> or <c>without other</c>, which also place the operation after the other one (S-WITH-1).</summary>
    public void AddDependence(OperationSymbol operation, OperationSymbol other, bool isNegated, SourceLocation location)
    {
        if (!_dependences.TryAdd((operation, other), isNegated) && _dependences[(operation, other)] != isNegated)
        {
            diagnostics.Report(DiagnosticDescriptors.WithAndWithout, location, operation.Name, other.Name);
        }

        _edges.Add(new Edge(other, operation, operation, location, IsDependence: true));
    }

    public void Check()
    {
        var next = _operations.ToDictionary(o => o, _ => new List<OperationSymbol>());
        var valid = new List<Edge>();
        foreach (var edge in _edges)
        {
            if (IsRelated(edge) && IsWithinEnds(edge))
            {
                next[edge.First].Add(edge.Second);
                valid.Add(edge);
            }
        }

        foreach (var (start, path) in Cycles.Find(next))
        {
            var first = start;
            SourceLocation? location = null;
            foreach (var second in path)
            {
                // Where the program itself says it, if it does: a capability's source can't be changed.
                var edge = valid.Where(e => e.First == first && e.Second == second).OrderBy(e => !e.StatedBy.Origin.IsApplication).First();
                location = location is null || edge.StatedBy.Origin.IsApplication ? edge.Statement : location;
                first = second;
            }

            diagnostics.Report(DiagnosticDescriptors.ContradictingOrders, location,
                $"'{start.Name}' comes before {string.Join(", which comes before ", path.Select(o => $"'{o.Name}'"))}");
        }
    }

    private bool IsRelated(Edge edge)
    {
        var other = edge.First == edge.StatedBy ? edge.Second : edge.First;
        if (_reasons[edge.StatedBy] is not { } reason || _reasons[other] is not { } otherReason)
        {
            return false;
        }

        if (reason != otherReason)
        {
            diagnostics.Report(DiagnosticDescriptors.UnrelatedOperations, edge.Statement, edge.StatedBy.Name, other.Name,
                _parents.TryGetValue(edge.StatedBy, out var parent) ? $"a child can name only the other children of '{parent.Name}'"
                : _parents.TryGetValue(other, out parent) ? $"that is a child of '{parent.Name}', and only its other children can"
                : "they never occur for the same reason");
            return false;
        }

        if (_defaults.Contains(other))
        {
            diagnostics.Report(DiagnosticDescriptors.UnrelatedOperations, edge.Statement, edge.StatedBy.Name, other.Name,
                "that is the default, which is considered after all others and occurs only if none of them did");
            return false;
        }

        return true;
    }

    /// <summary>Nothing comes after an operation that is <c>after all</c>, or before one that is <c>before all</c>.</summary>
    private bool IsWithinEnds(Edge edge)
    {
        var (beyond, end, word) = _ends.TryGetValue(edge.First, out var isBefore) && !isBefore ? (edge.Second, edge.First, "after")
            : _ends.TryGetValue(edge.Second, out isBefore) && isBefore ? (edge.First, edge.Second, "before")
            : (null, null, "");
        if (beyond is null)
        {
            return true;
        }

        var hint = edge.StatedBy == beyond && !edge.IsDependence && !_ends.ContainsKey(beyond) ? $"; if it can share that place, write '{word} all' here too" : "";
        diagnostics.Report(DiagnosticDescriptors.BeyondTheEnd, edge.Statement, beyond.Name, word, end!.Name, hint);
        return false;
    }
}
