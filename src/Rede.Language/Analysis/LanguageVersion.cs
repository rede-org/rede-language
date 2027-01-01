using System.Collections.Immutable;
using System.Globalization;

namespace Rede.Language.Analysis;

/// <summary>
/// A version of the Rede language (syntax and semantics), independent of the tool version.
/// One tool release supports several language versions; features are gated with <see cref="LanguageFeatures"/>.
/// </summary>
public readonly record struct LanguageVersion(int Major, int Minor, int Patch) : IComparable<LanguageVersion>
{
    public static LanguageVersion V0_1_0 { get; } = new(0, 1, 0);

    public static LanguageVersion V0_2_0 { get; } = new(0, 2, 0);

    public static LanguageVersion V0_3_0 { get; } = new(0, 3, 0);

    /// <summary>Every language version this build can analyze, oldest first. Add new versions here.</summary>
    public static ImmutableArray<LanguageVersion> Supported { get; } = [V0_1_0, V0_2_0, V0_3_0];

    public static LanguageVersion Latest => Supported[^1];

    public bool IsSupported => Supported.Contains(this);

    /// <summary>Parses <c>major.minor.patch</c>, or <c>latest</c>.</summary>
    public static bool TryParse(string? text, out LanguageVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        text = text.Trim();
        if (string.Equals(text, "latest", StringComparison.OrdinalIgnoreCase))
        {
            version = Latest;
            return true;
        }

        var parts = text.Split('.');
        if (parts.Length == 3
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor)
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
        {
            version = new LanguageVersion(major, minor, patch);
            return true;
        }

        return false;
    }

    public int CompareTo(LanguageVersion other) =>
        (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));

    public static bool operator <(LanguageVersion left, LanguageVersion right) => left.CompareTo(right) < 0;
    public static bool operator >(LanguageVersion left, LanguageVersion right) => left.CompareTo(right) > 0;
    public static bool operator <=(LanguageVersion left, LanguageVersion right) => left.CompareTo(right) <= 0;
    public static bool operator >=(LanguageVersion left, LanguageVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}

/// <summary>Language features that are gated by language version.</summary>
/// <remarks>Add a member for each feature introduced after the first language version.</remarks>
public enum LanguageFeature
{
    /// <summary>L008: a number in an operation's logic.</summary>
    NumberValues,

    /// <summary>L008: a number with a decimal point, wherever a number can be.</summary>
    Decimals,

    /// <summary>L008: <c>as</c> with a record.</summary>
    AsRecord,

    /// <summary>L014: a detail, or a context's primary value where a number or text is needed.</summary>
    ReadingData,

    /// <summary>L013: an operator between values, or <c>-</c> before one that isn't a written number.</summary>
    Arithmetic,

    /// <summary>L013: parentheses around a value.</summary>
    Grouping,

    /// <summary>L018: <c>to</c>.</summary>
    Converting,

    /// <summary>L017: a value inside a string.</summary>
    TextWithValues,

    /// <summary>L010: a qualification that compares two values.</summary>
    Conditions,

    /// <summary>L015: <c>is</c>, and <c>itself</c> as a value.</summary>
    ChangingData,

    /// <summary>L016: a type's name as a value, with or without data.</summary>
    NewInstances,

    /// <summary>L016: <c>evaluate name is value</c>. Before 0.2.0, any other naming is reported as <see cref="ChangingData"/>.</summary>
    NamingValues,

    /// <summary>L009: <c>when initialized</c> on an operation that requires contexts.</summary>
    StartingWithContexts,

    /// <summary>L005: <c>before</c> and <c>after</c>.</summary>
    OrderingOperations,

    /// <summary>L019: <c>with</c> and <c>without</c>.</summary>
    DependingOnOperations,

    /// <summary>L020: a parent in brackets after an operation's name.</summary>
    OperationHierarchies,

    /// <summary>L021: <c>default</c> on an operation with a parent.</summary>
    DefaultOperations,

    /// <summary>L022: the type <c>Bool</c>, and its values <c>True</c> and <c>False</c>.</summary>
    BoolValues,

    /// <summary>L023: comparisons as values, <c>not</c>, <c>&amp;&amp;</c> and <c>||</c>.</summary>
    Logic,

    /// <summary>L024: qualifiers on contexts and records.</summary>
    Qualifiers,

    /// <summary>L026: <c>verify</c> and <c>always</c>.</summary>
    Rules,
}

public static class LanguageFeatures
{
    /// <summary>The first language version in which a feature is available. Register new features here.</summary>
    public static LanguageVersion RequiredVersion(LanguageFeature feature) => feature switch
    {
        >= LanguageFeature.OrderingOperations when Enum.IsDefined(feature) => LanguageVersion.V0_3_0,
        _ when Enum.IsDefined(feature) => LanguageVersion.V0_2_0,
        _ => throw new ArgumentOutOfRangeException(nameof(feature), feature, null),
    };

    /// <summary>What was used, as the start of a sentence.</summary>
    public static string DisplayName(LanguageFeature feature) => feature switch
    {
        LanguageFeature.NumberValues => "A number as a value",
        LanguageFeature.Decimals => "A number with a decimal point",
        LanguageFeature.AsRecord => "Treating a value as a record",
        LanguageFeature.ReadingData => "Reading the data in a context",
        LanguageFeature.Arithmetic => "Arithmetic",
        LanguageFeature.Grouping => "Putting a value in parentheses",
        LanguageFeature.Converting => "Converting a value with 'to'",
        LanguageFeature.TextWithValues => "Putting a value in a string",
        LanguageFeature.Conditions => "A condition other than 'when initialized'",
        LanguageFeature.ChangingData => "Changing data with 'is'",
        LanguageFeature.NewInstances => "Making an instance with its type's name",
        LanguageFeature.NamingValues => "Naming a value with 'is'",
        LanguageFeature.StartingWithContexts => "Starting an application with contexts",
        LanguageFeature.OrderingOperations => "Ordering operations with 'before' and 'after'",
        LanguageFeature.DependingOnOperations => "Depending on another operation with 'with' or 'without'",
        LanguageFeature.Qualifiers => "A qualifier",
        LanguageFeature.Rules => "A rule that must hold",
        LanguageFeature.Logic => "A comparison or logic as a value",
        LanguageFeature.BoolValues => "'True' or 'False'",
        LanguageFeature.DefaultOperations => "'default'",
        LanguageFeature.OperationHierarchies => "An operation with a parent",
        _ => feature.ToString(),
    };

    public static bool IsAvailable(LanguageFeature feature, LanguageVersion version) => version >= RequiredVersion(feature);
}
