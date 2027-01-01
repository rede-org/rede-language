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

    /// <summary>False when analysis reported errors; the program is then partial and must not be compiled.</summary>
    public bool IsComplete { get; } = isComplete;
}

/// <summary>A capability package included in the program.</summary>
public sealed record IrCapability(string Id, string Version);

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
/// built-in types aren't listed. Consumers can use it to rebuild only what a change affects.
/// </summary>
public sealed record IrDataType(
    IrSymbolId Id,
    IrDataTypeKind Kind,
    string Description,
    ImmutableArray<IrField> Fields,
    ImmutableArray<IrSymbolId> DependsOn,
    SourceLocation? Location)
{
    /// <summary>G-QUAL-1: the questions that can be asked about it.</summary>
    public ImmutableArray<IrQualifier> Qualifiers { get; init; } = [];

    /// <summary>G-RULE-1: what must always hold for it. Only a context has any.</summary>
    public ImmutableArray<IrRule> Rules { get; init; } = [];

    public RedeType Type => RedeType.Named(Id.ToString());
}

/// <summary>
/// G-QUAL-1: a question about a context or record (S-QUAL-1). <see cref="Value"/> is of type <c>Bool</c>, and uses <see cref="IrThis"/> for
/// what is asked about, and <see cref="IrInput"/> for the values it is given (G-QUAL-3). No other qualifier of the type has the same <see cref="Phrase"/>.
/// </summary>
public sealed record IrQualifier(string Phrase, ImmutableArray<IrParameter> Parameters, IrExpression Value, SourceLocation? Location);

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

    /// <summary>Before every other operation that can occur for the same reason, apart from any that is this too (S-ORD-2).</summary>
    BeforeAll,
    AfterAll,
}

/// <summary>Orders an operation relative to another one, or to all others, and then <see cref="Operation"/> is null (G-OP-5).</summary>
public sealed record IrOrdering(IrOrderingRelation Relation, IrSymbolId? Operation, SourceLocation? Location);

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

/// <summary>
/// G-OP-7: the operation is a child of <see cref="Parent"/>, and has its turn as part of it (S-HIER-1). Each is the first of its
/// operation's qualifications. A child has no parameters, and its inputs are those of the closest parent that has some.
/// </summary>
public sealed record IrChildOf(IrSymbolId Parent, SourceLocation? Location) : IrQualification(Location);

/// <summary>G-OP-8: <c>default</c>: the operation occurs if none of its parent's other children did, once they have had their turns (S-DEF-1).</summary>
public sealed record IrDefault(SourceLocation? Location) : IrQualification(Location);

/// <summary>
/// G-OP-6: <c>with Operation</c>, or <c>without Operation</c> if <see cref="IsNegated"/>. The named operation must have occurred
/// for the same reason, or not, and has its turn before this one (S-WITH-1).
/// </summary>
public sealed record IrDependence(bool IsNegated, IrSymbolId Operation, SourceLocation? Location) : IrQualification(Location);

/// <summary>How an <see cref="IrCondition"/> or <see cref="IrComparison"/> compares its left side with its right side (S-WHEN-1).</summary>
public enum IrComparisonKind
{
    Equal,
    Less,
    Greater,
    LessOrEqual,
    GreaterOrEqual,
}

/// <summary>
/// G-OP-4: <c>when [not] left comparison right</c>. Both sides are of type <c>Num</c>, or for
/// <see cref="IrComparisonKind.Equal"/> possibly both <c>String</c>. Any other condition is an <see cref="IrHolds"/>.
/// </summary>
public sealed record IrCondition(
    bool IsNegated, IrComparisonKind Comparison, IrExpression Left, IrExpression Right, SourceLocation? Location) : IrQualification(Location);

/// <summary>G-OP-4, G-VAL-10: <c>when value</c>, where the value is of type <c>Bool</c> and isn't an <see cref="IrCondition"/>.</summary>
public sealed record IrHolds(IrExpression Value, SourceLocation? Location) : IrQualification(Location);

/// <summary>G-RULE-1: a <c>Bool</c> that must always be <c>True</c> for a context, which is an <see cref="IrThis"/> in it (S-RULE-1).</summary>
public sealed record IrRule(IrExpression Value, SourceLocation? Location);

/// <summary>G-RULE-2: a <c>Bool</c> that must be <c>True</c> when the operation is done (S-RULE-2). It has no part in whether the operation occurs.</summary>
public sealed record IrVerify(IrExpression Value, SourceLocation? Location) : IrQualification(Location);

// ---- Procedural code (operation bodies) ----

public abstract record IrStatement(SourceLocation? Location);

/// <summary>
/// Evaluates a context, or several together (<see cref="IrOperable"/>), so that the operations they qualify occur
/// (S-EVAL-1, S-EVAL-2).
/// </summary>
public sealed record IrEvaluate(IrExpression Target, SourceLocation? Location) : IrStatement(Location);

public abstract record IrExpression(RedeType Type, SourceLocation? Location);

/// <summary>A literal. <see cref="Value"/> is a <see cref="string"/>, <see cref="RedeNumber"/> or <see cref="bool"/>.</summary>
public sealed record IrLiteral(RedeType Type, object Value, SourceLocation? Location) : IrExpression(Type, Location);

/// <summary>
/// An input context (G-VAL-4, S-INPUT-1): the very context given to the operation's parameter called <see cref="Name"/>,
/// or to its parent's, not a copy of it.
/// </summary>
public sealed record IrInput(string Name, RedeType Type, SourceLocation? Location) : IrExpression(Type, Location);

/// <summary>
/// Reading one of the data of a context or record as it is at that moment (S-DATA-1): <see cref="Name"/> is the field's, and
/// <c>itself</c> for the primary value. Every read of a primary value is one of these, even though source doesn't write it.
/// </summary>
public sealed record IrRead(IrExpression Value, string Name, RedeType Type, SourceLocation? Location) : IrExpression(Type, Location);

/// <summary>
/// <c>name is value</c> (S-NEW-1), for a name that the operation doesn't have yet. <see cref="IrNamed"/> uses it from the next
/// statement on. A context is shared with its other names, and anything else is copied (S-DATA-3).
/// </summary>
public sealed record IrNaming(string Name, IrExpression Value, SourceLocation? Location) : IrStatement(Location);

/// <summary>
/// <c>target is value</c> (S-DATA-2). Every value is worked out, and then the targets are set from left to right.
/// </summary>
public sealed record IrChange(ImmutableArray<IrDataChange> Changes, SourceLocation? Location) : IrStatement(Location);

/// <summary>
/// New data for one place. <paramref name="Target"/> is the expression that reads the place, and what it reads is set instead:
/// in <c>segment(start)(x) is 5</c>, the <c>x</c> of the <c>start</c> that is inside <c>segment</c>. The value has its type.
/// </summary>
public sealed record IrDataChange(IrExpression Target, IrExpression Value);

/// <summary>A value that the operation has named with an earlier <see cref="IrNaming"/>. As a target, it is the named value itself.</summary>
public sealed record IrNamed(string Name, RedeType Type, SourceLocation? Location) : IrExpression(Type, Location);

/// <summary>
/// G-VAL-5: a new context or record (S-NEW-1). Each of its data has its given value, or else its default (S-STATE-1). The
/// values are worked out in the order written, before the instance is made.
/// </summary>
public sealed record IrInstance(RedeType Type, ImmutableArray<IrGivenData> Data, SourceLocation? Location) : IrExpression(Type, Location);

/// <summary>A value for one of the data of an <see cref="IrInstance"/>. The name is the field's, and <c>itself</c> for the primary value.</summary>
public sealed record IrGivenData(string Name, IrExpression Value);

/// <summary>What an <see cref="IrOperator"/> does (S-NUM-2).</summary>
public enum IrOperatorKind
{
    Add,
    Subtract,
    Multiply,
    Divide,
    Remainder,

    /// <summary><c>+</c> with text on both sides (S-TEXT-1).</summary>
    Join,
}

/// <summary>
/// <c>left operator right</c> (S-NUM-2). The right side is always a <c>Num</c>, or a <c>String</c> to join. The type is the left side's (S-NUM-3): if that
/// is a context or record, the operator works on its primary value, and the result is a new instance with the left side's
/// other data.
/// </summary>
public sealed record IrOperator(IrOperatorKind Operator, IrExpression Left, IrExpression Right, SourceLocation? Location)
    : IrExpression(Left.Type, Location);

/// <summary><c>-value</c> (S-NUM-2), with the type of the value, in the same way as <see cref="IrOperator"/>. A written <c>-1</c> is a literal instead.</summary>
public sealed record IrNegative(IrExpression Value, SourceLocation? Location) : IrExpression(Value.Type, Location);

/// <summary>
/// G-VAL-10: <c>left comparison right</c>, a <c>Bool</c> (S-BOOL-2). Both sides are of type <c>Num</c>, or for
/// <see cref="IrComparisonKind.Equal"/> possibly both <c>String</c> or both <c>Bool</c>.
/// </summary>
public sealed record IrComparison(IrComparisonKind Comparison, IrExpression Left, IrExpression Right, SourceLocation? Location)
    : IrExpression(RedeType.Bool, Location);

/// <summary>G-VAL-10: <c>not value</c>, where the value is of type <c>Bool</c>.</summary>
public sealed record IrNot(IrExpression Value, SourceLocation? Location) : IrExpression(RedeType.Bool, Location);

/// <summary>
/// G-VAL-10: <c>left || right</c> if <see cref="IsOr"/>, and otherwise <c>left &amp;&amp; right</c>. Both sides are of type <c>Bool</c>.
/// The right one is worked out only if the left one doesn't settle the result (S-BOOL-2).
/// </summary>
public sealed record IrLogic(bool IsOr, IrExpression Left, IrExpression Right, SourceLocation? Location) : IrExpression(RedeType.Bool, Location);

/// <summary>What a qualifier or an <see cref="IrRule"/> is about, in its value (G-QUAL-1, G-RULE-1).</summary>
public sealed record IrThis(RedeType Type, SourceLocation? Location) : IrExpression(Type, Location);

/// <summary>
/// G-QUAL-2: the answer of the qualifier with the phrase <see cref="Phrase"/> of <see cref="DataType"/>, asked about <see cref="Value"/>, which
/// is of that type.
/// </summary>
public sealed record IrQualifierUse(IrSymbolId DataType, string Phrase, ImmutableArray<IrExpression> Arguments, IrExpression Value, SourceLocation? Location) : IrExpression(RedeType.Bool, Location);

/// <summary>
/// <c>value to String</c> (S-TO-1): the text that a <c>Num</c> or <c>Bool</c> is written as. When the target is a context or record, an
/// <see cref="IrAs"/> is around it.
/// </summary>
public sealed record IrConvert(IrExpression Value, RedeType Type, SourceLocation? Location) : IrExpression(Type, Location);

/// <summary>A string with values in it (S-TEXT-1): its parts in order, each of type <c>String</c>.</summary>
public sealed record IrText(ImmutableArray<IrExpression> Parts, SourceLocation? Location) : IrExpression(RedeType.String, Location);

/// <summary><c>value as Type</c> (G-VAL-2): a new instance of the context or record <see cref="Context"/> whose primary value is <see cref="Value"/>.</summary>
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
