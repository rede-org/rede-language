using System.Collections.Immutable;
using Rede.Language.Analysis;
using Rede.Language.Semantics;
using Rede.Language.Text;

namespace Rede.Language.Ir;

// The analyzed program. A Rede program is a set of declarations (contexts, operations, behaviors,
// compositions) gathered from the application and from capability packages, not a sequence of statements.
// Procedural code exists only inside operation bodies. Every name is resolved to a symbol id and every
// expression has a type, so consumers never repeat analysis. Serialized via Export/ContractMapper.
//
// PROVISIONAL: the concepts are settled, the details will follow .dev/Language/Grammar.md.

/// <summary>Where a declaration or document came from.</summary>
public readonly record struct IrOrigin
{
    /// <summary>
    /// Begins every origin that is Rede's own rather than a capability's. No capability id may begin with it,
    /// so a capability can be called anything else, <c>app</c> included.
    /// </summary>
    public const char ReservedPrefix = '$';

    private IrOrigin(string? capabilityId) => CapabilityId = capabilityId;

    public static IrOrigin Application { get; } = new(null);

    public static IrOrigin Capability(string id) => new(id);

    /// <summary>The capability id, or null for application code.</summary>
    public string? CapabilityId { get; }

    public bool IsApplication => CapabilityId is null;

    /// <summary><c>$app</c>, or the capability id.</summary>
    public override string ToString() => CapabilityId ?? $"{ReservedPrefix}app";
}

/// <summary>
/// A program-wide symbol identity: <c>&lt;origin&gt;:&lt;name&gt;</c>. A name never contains ':' but a
/// capability id may, so the last ':' is the one that separates them.
/// </summary>
public readonly record struct IrSymbolId(IrOrigin Origin, string Name)
{
    public override string ToString() => $"{Origin}:{Name}";
}

public sealed class IrProgram(
    LanguageVersion languageVersion,
    ImmutableArray<IrCapability> capabilities,
    ImmutableArray<IrDocument> documents,
    ImmutableArray<IrDataType> contexts,
    ImmutableArray<IrDataType> records,
    ImmutableArray<IrOperation> operations,
    ImmutableArray<IrBehavior> behaviors,
    ImmutableArray<IrComposition> compositions,
    bool isComplete)
{
    public LanguageVersion LanguageVersion { get; } = languageVersion;
    public ImmutableArray<IrCapability> Capabilities { get; } = capabilities;
    public ImmutableArray<IrDocument> Documents { get; } = documents;

    /// <summary>Context types: containers for potentially persistent, changeable state. Only contexts can be evaluated.</summary>
    public ImmutableArray<IrDataType> Contexts { get; } = contexts;

    /// <summary>Record types: organized data for use within contexts, or locally within an operation.</summary>
    public ImmutableArray<IrDataType> Records { get; } = records;

    public ImmutableArray<IrOperation> Operations { get; } = operations;
    public ImmutableArray<IrBehavior> Behaviors { get; } = behaviors;
    public ImmutableArray<IrComposition> Compositions { get; } = compositions;

    /// <summary>False when analysis reported errors; the program is then partial and must not be compiled.</summary>
    public bool IsComplete { get; } = isComplete;
}

/// <summary>A capability package included in the program; <see cref="Alias"/> is set by source aliasing.</summary>
public sealed record IrCapability(string Id, string Version, string? Alias);

public sealed record IrDocument(string Path, IrOrigin Origin);

// ---- Declarations ----

public enum IrDataTypeKind
{
    Context,
    Record,
}

/// <summary>
/// A declared context or record type (G-DATA-1). <see cref="Description"/> is the declaration's prose,
/// normalized to single spaces, from which the field types were taken.
/// <see cref="DependsOn"/> lists the declarations this one refers to (each once, in order of first mention);
/// built-in types aren't listed. Reder and the compiler use it to rebuild only what a change affects.
/// </summary>
public sealed record IrDataType(
    IrSymbolId Id,
    IrDataTypeKind Kind,
    string Description,
    ImmutableArray<IrField> Fields,
    ImmutableArray<IrSymbolId> DependsOn,
    SourceLocation? Location)
{
    public RedeType Type => RedeType.Named(Id.ToString());
}

/// <summary>
/// A data value of a context or record (G-DATA-3). <see cref="IsPrimary"/> marks the type's primary value
/// (<c>itself</c>, or the sole value of an unnamed single-type declaration). <see cref="Default"/> is the
/// effective default: the stand-in if given, else the built-in type's default; null means "the default
/// instance of the field's (record) type". <see cref="TypeLocation"/> is where the type was found in the description.
/// </summary>
public sealed record IrField(
    string Name,
    RedeType Type,
    bool IsPrimary,
    IrLiteral? Default,
    bool IsDefaultExplicit,
    SourceLocation? Location,
    SourceLocation? TypeLocation);

public enum IrOrderingRelation
{
    Before,
    After,
}

/// <summary>Orders an operation relative to another operation, referenced by id (operations are never invoked).</summary>
public sealed record IrOrdering(IrOrderingRelation Relation, IrSymbolId Operation);

/// <summary>
/// An operation (G-OP-1). It occurs when its <see cref="Qualifications"/> hold and contexts matching its
/// <see cref="Parameters"/> are evaluated. <see cref="Body"/> is its logic (empty for qualification-only
/// operations). <see cref="IsExternal"/> marks an operation declared by a capability without logic: its body
/// is supplied per target by bindings. <see cref="DependsOn"/> lists the declarations it refers to.
/// </summary>
public sealed record IrOperation(
    IrSymbolId Id,
    string Description,
    ImmutableArray<IrParameter> Parameters,
    ImmutableArray<IrQualification> Qualifications,
    ImmutableArray<IrOrdering> Ordering,
    ImmutableArray<IrStatement> Body,
    bool IsExternal,
    ImmutableArray<IrSymbolId> DependsOn,
    SourceLocation? Location);

/// <summary>A context the operation requires (G-OP-2): named in the parameters, typed by the description.</summary>
public sealed record IrParameter(string Name, RedeType Type, SourceLocation? Location, SourceLocation? TypeLocation);

/// <summary>A qualification: part of an operation's "when" (G-OP-3).</summary>
public abstract record IrQualification(SourceLocation? Location);

/// <summary><c>when initialized</c>: the operation occurs when the application starts (S-INIT-1).</summary>
public sealed record IrWhenInitialized(SourceLocation? Location) : IrQualification(Location);

/// <summary>A behavior: encapsulates operations under some circumstances.</summary>
public sealed record IrBehavior(IrSymbolId Id, ImmutableArray<IrSymbolId> Operations, SourceLocation? Location);

/// <summary>A composition: encapsulates a dynamic set of contexts.</summary>
public sealed record IrComposition(IrSymbolId Id, ImmutableArray<IrSymbolId> Contexts, SourceLocation? Location);

// ---- Procedural code (operation bodies) ----

public abstract record IrStatement(SourceLocation? Location);

/// <summary>
/// Evaluates a context, or several together (<see cref="IrOperable"/>), so that the operations they qualify occur
/// (S-EVAL-1, S-EVAL-2).
/// </summary>
public sealed record IrEvaluate(IrExpression Target, SourceLocation? Location) : IrStatement(Location);

public sealed record IrExpressionStatement(IrExpression Expression, SourceLocation? Location) : IrStatement(Location);

public abstract record IrExpression(RedeType Type, SourceLocation? Location);

/// <summary>A literal. <see cref="Value"/> is a <see cref="string"/>, <see cref="decimal"/> or <see cref="bool"/>.</summary>
public sealed record IrLiteral(RedeType Type, object Value, SourceLocation? Location) : IrExpression(Type, Location);

/// <summary>
/// An input context (G-VAL-4, S-INPUT-1): the very context given to the operation's parameter called <see cref="Name"/>,
/// not a copy of it.
/// </summary>
public sealed record IrInput(string Name, RedeType Type, SourceLocation? Location) : IrExpression(Type, Location);

/// <summary>Creates an instance of a context type.</summary>
public sealed record IrContextInstance(IrSymbolId Context, ImmutableArray<IrFieldValue> Fields, SourceLocation? Location)
    : IrExpression(RedeType.Named(Context.ToString()), Location);

public sealed record IrFieldValue(string Name, IrExpression Value);

/// <summary>Refers to a context type, e.g. in a condition.</summary>
public sealed record IrContextTypeReference(IrSymbolId Context, SourceLocation? Location)
    : IrExpression(RedeType.Named(Context.ToString()), Location);

public sealed record IrFieldAccess(IrExpression Target, string Field, RedeType Type, SourceLocation? Location)
    : IrExpression(Type, Location);

/// <summary><c>value as Context</c> (G-VAL-2): an instance of the context whose primary value is <see cref="Value"/>.</summary>
public sealed record IrAs(IrExpression Value, IrSymbolId Context, SourceLocation? Location)
    : IrExpression(RedeType.Named(Context.ToString()), Location);

/// <summary>
/// <c>&lt;value, value&gt;</c> (G-VAL-3): two or more contexts evaluated together, in the order written.
/// A single context in angle brackets is that context, so it never appears as one of these.
/// </summary>
public sealed record IrOperable(ImmutableArray<IrExpression> Contexts, SourceLocation? Location)
    : IrExpression(RedeType.Operable, Location);

/// <summary>A construct that could not be analyzed; a diagnostic has already been reported.</summary>
public sealed record IrErrorExpression(SourceLocation? Location) : IrExpression(RedeType.Error, Location);
