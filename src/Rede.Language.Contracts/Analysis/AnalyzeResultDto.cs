using Rede.Language.Contracts.Diagnostics;
using Rede.Language.Contracts.Ir;

namespace Rede.Language.Contracts.Analysis;

/// <summary>
/// The result of an analysis, as printed by <c>rede-lang analyze/check --format json</c> and returned by
/// the server's <c>rede/analyze</c> method.
/// </summary>
public sealed record AnalyzeResultDto
{
    /// <summary>True when no error diagnostics were reported.</summary>
    public required bool Success { get; init; }

    public IReadOnlyList<DiagnosticDto> Diagnostics { get; set; } = [];

    /// <summary>The analyzed program; null when not requested. Partial when <see cref="Success"/> is false.</summary>
    public IrProgramDto? Ir { get; init; }
}
