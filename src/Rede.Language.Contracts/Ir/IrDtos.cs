using System.Text.Json.Serialization;
using Rede.Language.Contracts.Diagnostics;

namespace Rede.Language.Contracts.Ir;

// The serialized analyzed-program representation, consumed by Reder and Rede.Compiler.
//
// A Rede program is a set of declarations, not a sequence of statements: contexts (pure data types whose
// instances are application state), operations (procedural units with a "when" condition and optional
// ordering), behaviors and compositions. Declarations come from the application or from capability
// packages; every declaration records its origin. Operations declared without a body are external:
// per-target bindings implement them.
//
// PROVISIONAL: the concepts are settled, the details are not. Fields and node kinds will be finalized
// from .dev/Language/Grammar.md. Bump ContractVersions.Ir on breaking changes.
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
    public IReadOnlyList<IrBehaviorDto> Behaviors { get; set; } = [];
    public IReadOnlyList<IrCompositionDto> Compositions { get; set; } = [];
}

/// <summary>A capability package included in the program.</summary>
public sealed record IrCapabilityDto
{
    public required string Id { get; init; }
    public required string Version { get; init; }

    /// <summary>The alias source code gives the capability; null when no source aliases it.</summary>
    public string? Alias { get; init; }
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

    /// <summary>The declared name; may contain spaces, e.g. <c>Some Int</c>.</summary>
    public required string Name { get; init; }

    public required string Origin { get; init; }

    /// <summary>The declaration's prose description, normalized to single spaces.</summary>
    public required string Description { get; init; }

    public IReadOnlyList<IrFieldDto> Fields { get; set; } = [];

    /// <summary>
    /// Symbol ids of the declarations this one refers to, each once, in order of first mention (built-in types
    /// aren't listed). Use it to rebuild only what a change affects; see <see cref="IrProgramDto"/> remarks.
    /// </summary>
    public IReadOnlyList<string> DependsOn { get; set; } = [];

    public LocationDto? Location { get; init; }
}

/// <summary>A data value of a context or record (grammar G-DATA-3, G-DATA-4).</summary>
public sealed record IrFieldDto
{
    /// <summary>The data name; <c>itself</c> for the primary value.</summary>
    public required string Name { get; init; }

    /// <summary>A built-in type name (e.g. <c>Int</c>), a record's symbol id, or <c>?error</c>.</summary>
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

    /// <summary>The contexts the operation requires (G-OP-2), in description order.</summary>
    public IReadOnlyList<IrParameterDto> Parameters { get; set; } = [];

    /// <summary>The qualifications (G-OP-3): part of the operation's "when".</summary>
    public IReadOnlyList<IrQualificationDto> Qualifications { get; set; } = [];

    /// <summary>Explicit ordering relative to other operations, referenced by id.</summary>
    public IReadOnlyList<IrOrderingDto> Ordering { get; set; } = [];

    /// <summary>The operation's logic; empty for qualification-only and external operations.</summary>
    public IReadOnlyList<IrStatementDto> Body { get; set; } = [];

    /// <summary>True for an operation declared by a capability without logic: per-target bindings supply its body.</summary>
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
public abstract record IrQualificationDto
{
    public LocationDto? Location { get; init; }
}

/// <summary><c>when initialized</c>: the operation occurs when the application starts.</summary>
public sealed record IrWhenInitializedDto : IrQualificationDto;

public sealed record IrOrderingDto
{
    /// <summary><c>before</c> or <c>after</c>.</summary>
    public required string Relation { get; init; }

    /// <summary>Id of the operation this one is ordered against.</summary>
    public required string Operation { get; init; }
}

/// <summary>A behavior: encapsulates operations under some circumstances.</summary>
public sealed record IrBehaviorDto
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Origin { get; init; }

    /// <summary>Ids of the operations the behavior encapsulates.</summary>
    public IReadOnlyList<string> Operations { get; set; } = [];

    public LocationDto? Location { get; init; }
}

/// <summary>A composition: encapsulates a dynamic set of contexts.</summary>
public sealed record IrCompositionDto
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Origin { get; init; }

    /// <summary>Ids of the context types the composition encapsulates.</summary>
    public IReadOnlyList<string> Contexts { get; set; } = [];

    public LocationDto? Location { get; init; }
}

// ---- Procedural code (operation bodies) ----

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(IrEvaluateStatementDto), "evaluate")]
[JsonDerivedType(typeof(IrExpressionStatementDto), "expression")]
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

public sealed record IrExpressionStatementDto : IrStatementDto
{
    public required IrExpressionDto Expression { get; init; }
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(IrLiteralDto), "literal")]
[JsonDerivedType(typeof(IrInputDto), "input")]
[JsonDerivedType(typeof(IrContextInstanceDto), "contextInstance")]
[JsonDerivedType(typeof(IrContextTypeReferenceDto), "contextType")]
[JsonDerivedType(typeof(IrFieldAccessDto), "fieldAccess")]
[JsonDerivedType(typeof(IrAsDto), "as")]
[JsonDerivedType(typeof(IrOperableDto), "operable")]
[JsonDerivedType(typeof(IrErrorExpressionDto), "error")]
public abstract record IrExpressionDto
{
    /// <summary>The resolved type name, e.g. <c>text</c>, a context type id, or <c>?error</c>.</summary>
    public required string Type { get; init; }

    public LocationDto? Location { get; init; }
}

/// <summary>A literal value. <see cref="Value"/> is the canonical text form (invariant culture).</summary>
public sealed record IrLiteralDto : IrExpressionDto
{
    public required string Value { get; init; }
}

/// <summary>
/// An input context: the very context given to one of the operation's own parameters (grammar G-VAL-4, semantics
/// S-INPUT-1). Its type is the parameter's.
/// </summary>
public sealed record IrInputDto : IrExpressionDto
{
    /// <summary>The parameter's name, which is unique within the operation.</summary>
    public required string Name { get; init; }
}

/// <summary>Creates an instance of a context type.</summary>
public sealed record IrContextInstanceDto : IrExpressionDto
{
    /// <summary>Id of the context type.</summary>
    public required string Context { get; init; }

    public IReadOnlyList<IrFieldValueDto> Fields { get; set; } = [];
}

public sealed record IrFieldValueDto
{
    public required string Name { get; init; }
    public required IrExpressionDto Value { get; init; }
}

/// <summary>Refers to a context type, e.g. in a condition.</summary>
public sealed record IrContextTypeReferenceDto : IrExpressionDto
{
    public required string Context { get; init; }
}

public sealed record IrFieldAccessDto : IrExpressionDto
{
    public required IrExpressionDto Target { get; init; }
    public required string Field { get; init; }
}

/// <summary><c>value as Context</c>: an instance of the context whose primary value is <see cref="Value"/>.</summary>
public sealed record IrAsDto : IrExpressionDto
{
    public required IrExpressionDto Value { get; init; }

    /// <summary>The context's symbol id.</summary>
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
