using System.Diagnostics.CodeAnalysis;

namespace Rede.Language.Semantics;

/// <summary>
/// A Rede type, compared by name. Built-in types are listed in .dev/Language/Glossary.md ("Built-in types");
/// declared contexts and records are named by their symbol id (e.g. <c>$app:Position</c>).
/// <see cref="Error"/> marks something that failed analysis and is compatible with everything,
/// so one error does not cascade into many.
/// </summary>
public sealed record RedeType
{
    private RedeType(string name, object? builtInDefault)
    {
        Name = name;
        BuiltInDefault = builtInDefault;
    }

    /// <summary>Glossary: <c>Num</c>, an exact number of any size (S-NUM-1). Default 0.</summary>
    public static RedeType Num { get; } = new("Num", RedeNumber.Zero);

    /// <summary>Glossary: <c>String</c>, a sequence of characters. Default "" (empty).</summary>
    public static RedeType String { get; } = new("String", "");

    /// <summary>Several contexts evaluated together (G-VAL-3). Source can't name this type yet, so it isn't in <see cref="BuiltIns"/>.</summary>
    public static RedeType Operable { get; } = new("Operable", null);

    public static RedeType Error { get; } = new("?error", null);

    /// <summary>Every built-in type, by name. Add new built-in types here and to the glossary.</summary>
    public static IReadOnlyList<RedeType> BuiltIns { get; } = [Num, String];

    /// <summary>Names kept for number types that may come later (G-NAME-2), so that adding one never breaks a program.</summary>
    public static IReadOnlyList<string> ReservedNames { get; } = ["Byte", "Short", "Int", "Long", "Float"];

    /// <summary>A declared type (context or record), named by its symbol id.</summary>
    public static RedeType Named(string name) => new(name, null);

    public string Name { get; }

    /// <summary>A built-in type's default value; null for declared types (whose default is their own defaults).</summary>
    public object? BuiltInDefault { get; }

    public bool IsBuiltIn => BuiltIns.Contains(this);

    public bool IsError => this == Error;

    /// <summary>Whether a value of <paramref name="source"/> can be used where <paramref name="target"/> is expected.</summary>
    public static bool IsAssignable(RedeType source, RedeType target) =>
        source.IsError || target.IsError || source == target;

    public static bool TryGetBuiltIn(string name, [NotNullWhen(true)] out RedeType? type)
    {
        type = BuiltIns.FirstOrDefault(t => t.Name == name);
        return type is not null;
    }

    // Equality by name only (the default value is determined by the name).
    public bool Equals(RedeType? other) => other is not null && Name == other.Name;

    public override int GetHashCode() => Name.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => Name;
}
