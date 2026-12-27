namespace Rede.Language.Contracts.Diagnostics;

/// <summary>A diagnostic as reported over the wire (CLI JSON output and server responses).</summary>
public sealed record DiagnosticDto
{
    /// <summary>Stable diagnostic code, e.g. <c>RL2001</c>.</summary>
    public required string Code { get; init; }

    /// <summary>One of <see cref="DiagnosticSeverityNames"/>.</summary>
    public required string Severity { get; init; }

    public required string Message { get; init; }

    /// <summary>Source location, when the diagnostic relates to source text.</summary>
    public LocationDto? Location { get; init; }
}

/// <summary>Severity values used in <see cref="DiagnosticDto.Severity"/>.</summary>
public static class DiagnosticSeverityNames
{
    public const string Error = "error";
    public const string Warning = "warning";
    public const string Info = "info";
}

/// <summary>
/// A range in a source document. <see cref="Start"/> and <see cref="Length"/> are UTF-16 character offsets;
/// lines and columns are 1-based. The end position is exclusive.
/// </summary>
public sealed record LocationDto
{
    public required string Path { get; init; }
    public required int Start { get; init; }
    public required int Length { get; init; }
    public required int StartLine { get; init; }
    public required int StartColumn { get; init; }
    public required int EndLine { get; init; }
    public required int EndColumn { get; init; }
}
