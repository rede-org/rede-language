using System.Diagnostics.CodeAnalysis;
using Rede.Language.Analysis;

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

    /// <summary>Glossary: <c>Bool</c>, either <c>True</c> or <c>False</c> (S-BOOL-1). Default <c>False</c>.</summary>
    public static RedeType Bool { get; } = new("Bool", false);

    /// <summary>Several contexts evaluated together (G-VAL-3). Source can't name this type yet, so it isn't in <see cref="BuiltIns"/>.</summary>
    public static RedeType Operable { get; } = new("Operable", null);

    public static RedeType Error { get; } = new("?error", null);

    /// <summary>Every built-in type, by name. Add new built-in types here and to the glossary.</summary>
    public static IReadOnlyList<RedeType> BuiltIns { get; } = [Num, String, Bool];

    /// <summary>Names kept for number types that may come later (G-NAME-2), so that adding one never breaks a program.</summary>
    public static IReadOnlyList<string> ReservedNames { get; } = ["Byte", "Short", "Int", "Long", "Float"];

    /// <summary>A declared type (context or record), named by its symbol id.</summary>
    public static RedeType Named(string name) => new(name, null);

    public string Name { get; }

    /// <summary>A built-in type's default value; null for declared types (whose default is their own defaults).</summary>
    public object? BuiltInDefault { get; }

    /// <summary>
    /// Whether this is a built-in type in language <paramref name="version"/>. Before 0.3.0, <c>Bool</c> is a name like any
    /// other, and a capability written for such a version may have declared it. That is then what the name means.
    /// </summary>
    public bool IsBuiltInSince(LanguageVersion version) => IsBuiltIn && (this != Bool || version >= LanguageVersion.V0_3_0);

    public bool IsBuiltIn => BuiltIns.Contains(this);

    public bool IsError => this == Error;

    /// <summary>Whether a value of <paramref name="source"/> can be used where <paramref name="target"/> is expected.</summary>
    public static bool IsAssignable(RedeType source, RedeType target) =>
        source.IsError || target.IsError || source == target;

    public static bool TryGetBuiltIn(string name, LanguageVersion version, [NotNullWhen(true)] out RedeType? type)
    {
        type = BuiltIns.FirstOrDefault(t => t.Name == name && t.IsBuiltInSince(version));
        return type is not null;
    }

    // Equality by name only (the default value is determined by the name).
    public bool Equals(RedeType? other) => other is not null && Name == other.Name;

    public override int GetHashCode() => Name.GetHashCode(StringComparison.Ordinal);

    public override string ToString() => Name;
}
