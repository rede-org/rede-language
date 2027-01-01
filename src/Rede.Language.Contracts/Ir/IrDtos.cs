using System.Text.Json.Serialization;
using Rede.Language.Contracts.Diagnostics;

namespace Rede.Language.Contracts.Ir;

// The serialized analyzed-program representation, consumed by compilers, editors and other tools.
//
// A Rede program is a set of declarations, not a sequence of statements: contexts (pure data types whose
// instances are application state), records, and operations (procedural units with a "when" condition and
// optional ordering). Declarations come from the application or from capability packages; every declaration
// records its origin. Operations declared without a body are external: per-target bindings implement them.
//
// Only what the language can produce has a shape here. New parts and node kinds are added with their features. Bump ContractVersions.Ir on breaking changes.
//
// Symbol ids are "<origin>:<name>", where origin is "$app" (the application) or a capability id, which never
// begins with '$' (e.g. "rede.console:Text Output"). A capability id may contain ':'; a name never does.

/// <summary>The root of the serialized IR.</summary>
/// <remarks>
/// Incremental use: each declaration's <c>dependsOn</c> lists the declarations it refers to, so after a change a
/// consumer can rebuild a declaration only if it, or something it (transitively) depends on, changed. Note that
/// analysis itself is whole-program: adding, removing or renaming a declaration can change what other
/// declarations' names match (e.g. a description mentioning a newly declared type). Re-analyze the whole
/// program (cheap), then compare declarations and use <c>dependsOn</c> to decide what to recompile.
/// </remarks>
public sealed record IrProgramDto
{
    public int IrVersion { get; set; } = ContractVersions.Ir;

    /// <summary>The language version the program was analyzed against.</summary>
    public required string LanguageVersion { get; init; }

    /// <summary>
    /// True when analysis produced no errors. False means the IR is partial: erroneous constructs appear as
    /// error nodes or are omitted, and the program must not be compiled.
    /// </summary>
    public required bool IsComplete { get; init; }

    /// <summary>Capability packages that are part of the program.</summary>
    public IReadOnlyList<IrCapabilityDto> Capabilities { get; set; } = [];

    /// <summary>Every analyzed source document, application and capability alike.</summary>
    public IReadOnlyList<IrDocumentDto> Documents { get; set; } = [];

    /// <summary>Context types: containers for potentially persistent, changeable state. Only contexts can be evaluated.</summary>
    public IReadOnlyList<IrDataTypeDto> Contexts { get; set; } = [];

    /// <summary>Record types: organized data for use within contexts, or locally within an operation.</summary>
    public IReadOnlyList<IrDataTypeDto> Records { get; set; } = [];

    public IReadOnlyList<IrOperationDto> Operations { get; set; } = [];
}

/// <summary>A capability package included in the program.</summary>
public sealed record IrCapabilityDto
{
    public required string Id { get; init; }
    public required string Version { get; init; }
}

/// <summary>A source document and where it came from.</summary>
public sealed record IrDocumentDto
{
    public required string Path { get; init; }

    /// <summary><c>$app</c>, or the id of the capability the document belongs to.</summary>
    public required string Origin { get; init; }
}

/// <summary>A declared context or record type (grammar G-DATA-1).</summary>
public sealed record IrDataTypeDto
{
    public required string Id { get; init; }

    /// <summary>The declared name; may contain spaces, e.g. <c>Some Num</c>.</summary>
    public required string Name { get; init; }

    public required string Origin { get; init; }

    /// <summary>The declaration's prose description, normalized to single spaces.</summary>
    public required string Description { get; init; }

    public IReadOnlyList<IrFieldDto> Fields { get; set; } = [];

    /// <summary>The questions that can be asked about it (grammar G-QUAL-1), or null if it has none.</summary>
    public IReadOnlyList<IrQualifierDto>? Qualifiers { get; init; }

    /// <summary>
    /// What must always hold for it (grammar G-RULE-1, semantics S-RULE-1), or null if nothing is stated. Only contexts have any. A compiler
    /// that doesn't know this property would leave the rules out, so it has to refuse a <see cref="IrProgramDto.LanguageVersion"/> that
    /// it doesn't know.
    /// </summary>
    public IReadOnlyList<IrRuleDto>? Always { get; init; }

    /// <summary>
    /// Symbol ids of the declarations this one refers to, each once, in order of first mention (built-in types
    /// aren't listed). Use it to rebuild only what a change affects; see <see cref="IrProgramDto"/> remarks.
    /// </summary>
    public IReadOnlyList<string> DependsOn { get; set; } = [];

    public LocationDto? Location { get; init; }
}

/// <summary>
/// A rule that must hold for a context. It is checked only while the program runs: that it is here doesn't mean that it was proven.
/// </summary>
public sealed record IrRuleDto
{
    /// <summary>A <c>Bool</c> that must be <c>True</c>, where <see cref="IrThisDto"/> is the context.</summary>
    public required IrExpressionDto Value { get; init; }

    public LocationDto? Location { get; init; }
}

/// <summary>
/// A question about a context or record, which is answered with a <c>Bool</c> (grammar G-QUAL-1, semantics S-QUAL-1). An
/// <see cref="IrQualifierUseDto"/> asks it. Qualifiers never use themselves, directly or through others.
/// </summary>
public sealed record IrQualifierDto
{
    /// <summary>
    /// Its words, with single spaces, such as <c>is even</c> or <c>matches Num and Num</c>. No other qualifier of the type has the same ones.
    /// </summary>
    public required string Phrase { get; init; }

    /// <summary>The values that take the places of the types in the phrase, in order (grammar G-QUAL-3).</summary>
    public IReadOnlyList<IrParameterDto> Parameters { get; set; } = [];

    /// <summary>
    /// The answer, where <see cref="IrThisDto"/> is what is asked about, and an <see cref="IrInputDto"/> is one of <see cref="Parameters"/>.
    /// </summary>
    public required IrExpressionDto Value { get; init; }

    public LocationDto? Location { get; init; }
}

/// <summary>A data value of a context or record (grammar G-DATA-3, G-DATA-4).</summary>
public sealed record IrFieldDto
{
    /// <summary>The data name; <c>itself</c> for the primary value.</summary>
    public required string Name { get; init; }

    /// <summary>A built-in type name (e.g. <c>Num</c>), a record's symbol id, or <c>?error</c>.</summary>
    public required string Type { get; init; }

    /// <summary>True for the type's primary value (<c>itself</c>).</summary>
    public required bool IsPrimary { get; init; }

    /// <summary>The effective default value; null means the default instance of the field's (record) type.</summary>
    public IrLiteralDto? Default { get; init; }

    /// <summary>True when the default was given by a stand-in rather than taken from the type.</summary>
    public required bool IsDefaultExplicit { get; init; }

    /// <summary>Where the data is named.</summary>
    public LocationDto? Location { get; init; }

    /// <summary>Where the field's type name appears in the description.</summary>
    public LocationDto? TypeLocation { get; init; }
}

/// <summary>An operation (grammar G-OP-1): procedural logic that occurs when its qualifications hold.</summary>
public sealed record IrOperationDto
{
    public required string Id { get; init; }

    /// <summary>The declared name; may contain spaces, e.g. <c>Output Hello World</c>.</summary>
    public required string Name { get; init; }

    public required string Origin { get; init; }

    /// <summary>The declaration's prose description, normalized to single spaces; empty when there is none.</summary>
    public required string Description { get; init; }

    /// <summary>The contexts the operation requires (G-OP-2), in description order. A child (<see cref="IrChildOfDto"/>) has none.</summary>
    public IReadOnlyList<IrParameterDto> Parameters { get; set; } = [];

    /// <summary>The qualifications (G-OP-3): part of the operation's "when".</summary>
    public IReadOnlyList<IrQualificationDto> Qualifications { get; set; } = [];

    /// <summary>The orders that the operation states (G-OP-5). They never contradict those of another operation.</summary>
    public IReadOnlyList<IrOrderingDto> Ordering { get; set; } = [];

    /// <summary>The operation's logic; empty for qualification-only and external operations.</summary>
    public IReadOnlyList<IrStatementDto> Body { get; set; } = [];

    /// <summary>
    /// True for an operation declared by a capability without logic: per-target bindings supply its body. One that the
    /// capability itself gives children isn't external. It only groups them.
    /// </summary>
    public required bool IsExternal { get; init; }

    /// <summary>Symbol ids of the declarations this operation refers to (parameter types, contexts it evaluates, …).</summary>
    public IReadOnlyList<string> DependsOn { get; set; } = [];

    public LocationDto? Location { get; init; }
}

/// <summary>A context the operation requires.</summary>
public sealed record IrParameterDto
{
    public required string Name { get; init; }

    /// <summary>The context's symbol id, or <c>?error</c>.</summary>
    public required string Type { get; init; }

    public LocationDto? Location { get; init; }

    /// <summary>Where the parameter's type name appears in the description.</summary>
    public LocationDto? TypeLocation { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(IrWhenInitializedDto), "whenInitialized")]
[JsonDerivedType(typeof(IrConditionDto), "condition")]
[JsonDerivedType(typeof(IrHoldsDto), "holds")]
[JsonDerivedType(typeof(IrChildOfDto), "childOf")]
[JsonDerivedType(typeof(IrDefaultDto), "default")]
[JsonDerivedType(typeof(IrVerifyDto), "verify")]
[JsonDerivedType(typeof(IrWithDto), "with")]
[JsonDerivedType(typeof(IrWithoutDto), "without")]
public abstract record IrQualificationDto
{
    public LocationDto? Location { get; init; }
}

/// <summary>
/// <c>when initialized</c>: the operation occurs once when the application starts, if it was started with a context of each of
/// the operation's parameter types (semantics S-INIT-2). No two of its parameters have the same type.
/// </summary>
public sealed record IrWhenInitializedDto : IrQualificationDto;

/// <summary>
/// A comparison that must hold for the operation to occur (grammar G-OP-4). It is worked out when the operation's turn comes,
/// and a division by zero means that the operation doesn't occur (semantics S-WHEN-1). Any other condition is an <see cref="IrHoldsDto"/>.
/// </summary>
public sealed record IrConditionDto : IrQualificationDto
{
    /// <summary>Whether <c>not</c> reverses the comparison.</summary>
    public bool Negated { get; init; }

    /// <summary><c>equal</c>, <c>less</c>, <c>greater</c>, <c>lessOrEqual</c> or <c>greaterOrEqual</c>: how the left side compares with the right.</summary>
    public required string Comparison { get; init; }

    /// <summary>A <c>Num</c>, or for <c>equal</c> possibly a <c>String</c>. <see cref="Right"/> has the same type.</summary>
    public required IrExpressionDto Left { get; init; }

    public required IrExpressionDto Right { get; init; }
}

/// <summary>
/// A <c>Bool</c> that must be <c>True</c> for the operation to occur (grammar G-VAL-10). It is worked out when an
/// <see cref="IrConditionDto"/> would be, and a division by zero means the same.
/// </summary>
public sealed record IrHoldsDto : IrQualificationDto
{
    public required IrExpressionDto Value { get; init; }
}

/// <summary>
/// The operation is a child of another one (grammar G-OP-7, semantics S-HIER-1). It is considered each time its parent has
/// occurred, after the parent's own logic, and never otherwise. It has no <c>parameters</c> and isn't <c>whenInitialized</c>.
/// An <c>input</c> in it is one of its parent's, or its parent's parent's, and so on. An operation has one of these at most,
/// and parents never form a loop.
/// </summary>
public sealed record IrChildOfDto : IrQualificationDto
{
    /// <summary>Id of the parent.</summary>
    public required string Operation { get; init; }
}

/// <summary>
/// The operation occurs only if none of its parent's other children did, and has its turn after all of them, including those that
/// are <c>afterAll</c> (grammar G-OP-8, semantics S-DEF-1). Besides it, the operation has only an <see cref="IrChildOfDto"/>, and
/// no <c>ordering</c>. A parent has at most one such child.
/// </summary>
public sealed record IrDefaultDto : IrQualificationDto;

/// <summary>
/// A <c>Bool</c> that must be <c>True</c> when the operation is done, with everything that it evaluated and its children (grammar G-RULE-2,
/// semantics S-RULE-2). Otherwise the program stops. It has no part in whether the operation occurs, and is checked only while the
/// program runs: that it is here doesn't mean that it was proven.
/// </summary>
public sealed record IrVerifyDto : IrQualificationDto
{
    public required IrExpressionDto Value { get; init; }
}

/// <summary>
/// Another operation must have occurred for the same reason (grammar G-OP-6, semantics S-WITH-1). That one has its turn first,
/// which the operation's <c>ordering</c> doesn't repeat.
/// </summary>
public sealed record IrWithDto : IrQualificationDto
{
    /// <summary>Id of the other operation.</summary>
    public required string Operation { get; init; }
}

/// <summary>Another operation must not have occurred for the same reason. It too has its turn first. See <see cref="IrWithDto"/>.</summary>
public sealed record IrWithoutDto : IrQualificationDto
{
    /// <summary>Id of the other operation.</summary>
    public required string Operation { get; init; }
}

/// <summary>
/// Where an operation has its turn, compared with the others that can occur for the same reason (semantics S-ORD-2). It holds
/// whether or not they occur. What follows from several orders together isn't worked out here.
/// </summary>
public sealed record IrOrderingDto
{
    /// <summary>
    /// <c>before</c> or <c>after</c> one operation, or <c>beforeAll</c> or <c>afterAll</c>. Several operations can be
    /// <c>afterAll</c>, which then has no order among them, and in the same way <c>beforeAll</c>.
    /// </summary>
    public required string Relation { get; init; }

    /// <summary>Id of the operation this one is ordered against; absent for <c>beforeAll</c> and <c>afterAll</c>.</summary>
    public string? Operation { get; init; }

    public LocationDto? Location { get; init; }
}

// ---- Procedural code (operation bodies) ----

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(IrEvaluateStatementDto), "evaluate")]
[JsonDerivedType(typeof(IrNameStatementDto), "name")]
[JsonDerivedType(typeof(IrChangeStatementDto), "change")]
public abstract record IrStatementDto
{
    public LocationDto? Location { get; init; }
}

/// <summary>
/// Evaluates a context, or several together when the target is an <see cref="IrOperableDto"/>, so that the
/// operations they qualify occur.
/// </summary>
public sealed record IrEvaluateStatementDto : IrStatementDto
{
    public required IrExpressionDto Target { get; init; }
}

/// <summary>
/// Gives a value a name that <see cref="IrNamedDto"/> uses, from the next statement to the end of the operation (semantics
/// S-NEW-1). An operation gives each name once, and none is also a parameter. The name of a context is that context, and
/// anything else is copied (S-DATA-3).
/// </summary>
public sealed record IrNameStatementDto : IrStatementDto
{
    public required string Name { get; init; }

    public required IrExpressionDto Value { get; init; }
}

/// <summary>
/// Gives data of contexts and records, or named values, new values (semantics S-DATA-2). Every value is worked out first, in order, and then the
/// targets are set in order.
/// </summary>
public sealed record IrChangeStatementDto : IrStatementDto
{
    public required IReadOnlyList<IrDataChangeDto> Changes { get; init; }
}

/// <summary>New data for one place.</summary>
public sealed record IrDataChangeDto
{
    /// <summary>
    /// The expression that reads the place, and what it reads is set instead: with <c>read</c> x of <c>read</c> start of an
    /// input, the <c>x</c> of the <c>start</c> that is inside the input, not of a copy. A <c>named</c> alone is a number, text
    /// or record that the operation has named, which is replaced.
    /// </summary>
    public required IrExpressionDto Target { get; init; }

    /// <summary>Has the target's type. Where the source has <c>itself</c>, the target's expression is repeated.</summary>
    public required IrExpressionDto Value { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(IrLiteralDto), "literal")]
[JsonDerivedType(typeof(IrInputDto), "input")]
[JsonDerivedType(typeof(IrReadDto), "read")]
[JsonDerivedType(typeof(IrNamedDto), "named")]
[JsonDerivedType(typeof(IrNewDto), "new")]
[JsonDerivedType(typeof(IrOperatorDto), "operator")]
[JsonDerivedType(typeof(IrNegativeDto), "negative")]
[JsonDerivedType(typeof(IrComparisonDto), "comparison")]
[JsonDerivedType(typeof(IrNotDto), "not")]
[JsonDerivedType(typeof(IrLogicDto), "logic")]
[JsonDerivedType(typeof(IrThisDto), "this")]
[JsonDerivedType(typeof(IrQualifierUseDto), "qualifier")]
[JsonDerivedType(typeof(IrConvertDto), "convert")]
[JsonDerivedType(typeof(IrTextDto), "text")]
[JsonDerivedType(typeof(IrAsDto), "as")]
[JsonDerivedType(typeof(IrOperableDto), "operable")]
[JsonDerivedType(typeof(IrErrorExpressionDto), "error")]
public abstract record IrExpressionDto
{
    /// <summary>The resolved type name, e.g. <c>text</c>, a context type id, or <c>?error</c>.</summary>
    public required string Type { get; init; }

    public LocationDto? Location { get; init; }
}

/// <summary>
/// A literal value. <see cref="Value"/> is its text. For a <c>Num</c> that is the shortest form of an exact decimal of any
/// size: digits with <c>-</c> in front if it is negative, and a decimal point only if it isn't a whole number (S-NUM-1).
/// For a <c>Bool</c> it is <c>True</c> or <c>False</c> (S-BOOL-1).
/// </summary>
public sealed record IrLiteralDto : IrExpressionDto
{
    public required string Value { get; init; }
}

/// <summary>
/// An input context: the very context given to one of the operation's own parameters, or of its parent's if it is a child
/// (grammar G-VAL-4, semantics S-INPUT-1). Its type is the parameter's.
/// </summary>
public sealed record IrInputDto : IrExpressionDto
{
    /// <summary>The parameter's name, which is unique within the operation.</summary>
    public required string Name { get; init; }
}

/// <summary>
/// Reading one of the data of a context or record, as it is at that moment (semantics S-DATA-1). Reading a primary value
/// is always one of these, so a consumer never has to work out where a context stands for its primary value.
/// </summary>
public sealed record IrReadDto : IrExpressionDto
{
    /// <summary>The context or record that is read.</summary>
    public required IrExpressionDto Value { get; init; }

    /// <summary>The field's name; <c>itself</c> for the primary value.</summary>
    public required string Name { get; init; }
}

/// <summary>A value that the operation named in an earlier <see cref="IrNameStatementDto"/>.</summary>
public sealed record IrNamedDto : IrExpressionDto
{
    public required string Name { get; init; }
}

/// <summary>
/// A new instance of a context or record (semantics S-NEW-1). The given values are worked out in order, and then the instance
/// is made. Data that isn't given has its field's default.
/// </summary>
public sealed record IrNewDto : IrExpressionDto
{
    public required IReadOnlyList<IrGivenDataDto> Data { get; init; }
}

/// <summary>A value for one of the data of a new instance.</summary>
public sealed record IrGivenDataDto
{
    /// <summary>The field's name; <c>itself</c> for the primary value.</summary>
    public required string Name { get; init; }

    public required IrExpressionDto Value { get; init; }
}

/// <summary>
/// Two values and an operator (semantics S-NUM-2, and S-TEXT-1 for text). The type is that of <see cref="Left"/> (S-NUM-3). If it is a context or
/// record, the operator works on its primary value, and the result is a new instance of it whose other data are copied from
/// <see cref="Left"/>, which doesn't change.
/// </summary>
public sealed record IrOperatorDto : IrExpressionDto
{
    /// <summary><c>add</c>, <c>subtract</c>, <c>multiply</c>, <c>divide</c>, <c>remainder</c>, or <c>join</c> for text.</summary>
    public required string Operator { get; init; }

    /// <summary>Worked out first.</summary>
    public required IrExpressionDto Left { get; init; }

    /// <summary>Always a <c>Num</c>, or for <c>join</c> a <c>String</c>.</summary>
    public required IrExpressionDto Right { get; init; }
}

/// <summary>
/// The negative of a value (semantics S-NUM-2), whose type it keeps in the same way as <see cref="IrOperatorDto"/>.
/// A written negative number is a literal instead.
/// </summary>
public sealed record IrNegativeDto : IrExpressionDto
{
    public required IrExpressionDto Value { get; init; }
}

/// <summary>A comparison, which gives a <c>Bool</c> (grammar G-VAL-10, semantics S-BOOL-2).</summary>
public sealed record IrComparisonDto : IrExpressionDto
{
    /// <summary><c>equal</c>, <c>less</c>, <c>greater</c>, <c>lessOrEqual</c> or <c>greaterOrEqual</c>: how the left side compares with the right.</summary>
    public required string Comparison { get; init; }

    /// <summary>A <c>Num</c>, or for <c>equal</c> possibly a <c>String</c> or a <c>Bool</c>. <see cref="Right"/> has the same type.</summary>
    public required IrExpressionDto Left { get; init; }

    public required IrExpressionDto Right { get; init; }
}

/// <summary>The other <c>Bool</c> than its value, which is one too (semantics S-BOOL-2).</summary>
public sealed record IrNotDto : IrExpressionDto
{
    public required IrExpressionDto Value { get; init; }
}

/// <summary>
/// Two values of type <c>Bool</c>, combined into one (semantics S-BOOL-2). <see cref="Left"/> is worked out first. If it settles the
/// result, <see cref="Right"/> must not be worked out.
/// </summary>
public sealed record IrLogicDto : IrExpressionDto
{
    /// <summary><c>and</c> or <c>or</c>.</summary>
    public required string Operator { get; init; }

    public required IrExpressionDto Left { get; init; }

    public required IrExpressionDto Right { get; init; }
}

/// <summary>
/// In the value of an <see cref="IrQualifierDto"/> or <see cref="IrRuleDto"/>: the context or record that it is about. Its type is the one
/// that has the qualifier or rule.
/// </summary>
public sealed record IrThisDto : IrExpressionDto;

/// <summary>
/// The answer of a qualifier, a <c>Bool</c> (grammar G-QUAL-2, semantics S-QUAL-1): the value of the <see cref="IrQualifierDto"/>, worked out
/// with <see cref="Value"/> as <see cref="IrThisDto"/> and the <see cref="Arguments"/> as its parameters. Nothing changes because of it.
/// </summary>
public sealed record IrQualifierUseDto : IrExpressionDto
{
    /// <summary>Id of the context or record that has the qualifier.</summary>
    public required string DataType { get; init; }

    /// <summary>The <see cref="IrQualifierDto.Phrase"/>.</summary>
    public required string Phrase { get; init; }

    /// <summary>What is asked about, of that type.</summary>
    public required IrExpressionDto Value { get; init; }

    /// <summary>One value for each of the <see cref="IrQualifierDto.Parameters"/>, in order, worked out after <see cref="Value"/>.</summary>
    public IReadOnlyList<IrExpressionDto> Arguments { get; set; } = [];
}

/// <summary>
/// A <c>Num</c> or <c>Bool</c> as the text it is written as (semantics S-TO-1). The type is <c>String</c>, the only one that anything can be
/// converted to so far. Converting to a context or record is an <see cref="IrAsDto"/> around this.
/// </summary>
public sealed record IrConvertDto : IrExpressionDto
{
    /// <summary>A <c>Num</c> or a <c>Bool</c>.</summary>
    public required IrExpressionDto Value { get; init; }
}

/// <summary>
/// A <c>String</c> made of parts that are worked out in order and then joined (semantics S-TEXT-1). Each part is a
/// <c>String</c> itself: a number or <c>Bool</c> is in an <see cref="IrConvertDto"/>.
/// </summary>
public sealed record IrTextDto : IrExpressionDto
{
    public required IReadOnlyList<IrExpressionDto> Parts { get; init; }
}

/// <summary><c>value as Type</c>: a new instance of a context or record whose primary value is <see cref="Value"/>.</summary>
public sealed record IrAsDto : IrExpressionDto
{
    public required IrExpressionDto Value { get; init; }

    /// <summary>The symbol id of the context or record.</summary>
    public required string Context { get; init; }
}

/// <summary>
/// Two or more contexts evaluated together, in the order written (grammar G-VAL-3, semantics S-EVAL-2).
/// Appears only as the target of an evaluate statement. Its type is <c>Operable</c>.
/// </summary>
public sealed record IrOperableDto : IrExpressionDto
{
    public required IReadOnlyList<IrExpressionDto> Contexts { get; init; }
}

/// <summary>Stands in for a construct that could not be analyzed. Only present when the program is partial.</summary>
public sealed record IrErrorExpressionDto : IrExpressionDto;
