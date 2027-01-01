using System.Collections.Immutable;
using Rede.Language.Capabilities;
using Rede.Language.Diagnostics;
using Rede.Language.Ir;
using Rede.Language.Semantics;
using Rede.Language.Syntax;
using Rede.Language.Text;

namespace Rede.Language.Analysis;

public sealed record AnalysisOptions
{
    /// <summary>Requested language version (<c>major.minor.patch</c> or <c>latest</c>); null means latest.</summary>
    public string? LanguageVersion { get; init; }
}

/// <summary>Everything an analysis needs: application documents, capability packages, and options.</summary>
public sealed record AnalysisInput
{
    /// <summary>The application's source documents.</summary>
    public IReadOnlyList<SourceText> Documents { get; init; } = [];

    /// <summary>
    /// Capability packages that are part of the program, already resolved by the host
    /// (a development environment or build system, or the standalone CLI from local directories).
    /// </summary>
    public IReadOnlyList<CapabilityPackage> Capabilities { get; init; } = [];

    public AnalysisOptions Options { get; init; } = new();
}

/// <summary>The outcome of an analysis. Always contains a program; it is partial when <see cref="HasErrors"/> is true.</summary>
public sealed class AnalysisResult(IrProgram program, ImmutableArray<SyntaxTree> syntaxTrees, ImmutableArray<Diagnostic> diagnostics)
{
    public IrProgram Program { get; } = program;

    /// <summary>Syntax trees for every analyzed document: capability documents first, then application documents.</summary>
    public ImmutableArray<SyntaxTree> SyntaxTrees { get; } = syntaxTrees;

    public ImmutableArray<Diagnostic> Diagnostics { get; } = diagnostics;

    public bool HasErrors => Diagnostics.Any(d => d.IsError);
}

/// <summary>
/// The public entry point of the library. Runs the pipeline:
/// options → capability packages → lex + parse every document, again if any declares qualifiers → bind the whole program → IR.
/// Invalid source never throws; it produces diagnostics and a partial program.
/// </summary>
public static class RedeAnalyzer
{
    public static AnalysisResult Analyze(AnalysisInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var diagnostics = new DiagnosticBag();

        var languageVersion = ResolveLanguageVersion(input.Options.LanguageVersion, diagnostics);

        // Capability documents are parsed exactly like application documents: capabilities are Rede
        // declarations and cannot alter the grammar. Their declarations carry the capability as origin.
        var bindingDocuments = ImmutableArray.CreateBuilder<BindingDocument>();
        var capabilities = new List<CapabilityPackage>();
        foreach (var package in input.Capabilities)
        {
            if (!CapabilityPackage.IsValidIdentity(package.Id, package.Version))
            {
                diagnostics.Report(DiagnosticDescriptors.InvalidCapabilityIdentity, null, package.Id, package.Version);
                continue;
            }

            if (CapabilityPackage.IsReservedId(package.Id))
            {
                diagnostics.Report(DiagnosticDescriptors.ReservedCapabilityId, null, package.Id);
                continue;
            }

            if (capabilities.Any(c => c.Id == package.Id))
            {
                diagnostics.Report(DiagnosticDescriptors.DuplicateCapability, null, package.Id);
                continue;
            }

            var packageVersion = ResolvePackageLanguageVersion(package, languageVersion, diagnostics);
            capabilities.Add(package);
            foreach (var source in package.Documents)
            {
                bindingDocuments.Add(new BindingDocument(SyntaxTree.Parse(source, packageVersion, QualifierPhrases.None), IrOrigin.Capability(package.Id)));
            }
        }

        foreach (var source in input.Documents)
        {
            bindingDocuments.Add(new BindingDocument(SyntaxTree.Parse(source, languageVersion, QualifierPhrases.None), IrOrigin.Application));
        }

        // G-QUAL-2: where a qualifier is used can only be read once all of them are known.
        var phrases = QualifierPhrases.DeclaredIn(bindingDocuments.Select(d => d.Tree.Root));
        var documents = bindingDocuments.Select(d => d with { Tree = d.Tree.WithPhrases(phrases) }).ToImmutableArray();
        foreach (var document in documents)
        {
            diagnostics.AddRange(document.Tree.Diagnostics);
        }

        var declarations = new ProgramBinder(documents, diagnostics).Bind();

        var program = new IrProgram(
            languageVersion,
            [.. capabilities.Select(c => new IrCapability(c.Id, c.Version))],
            [.. documents.Select(d => new IrDocument(d.Tree.Source.Path, d.Origin))],
            declarations.Contexts,
            declarations.Records,
            declarations.Operations,
            isComplete: !diagnostics.HasErrors);

        return new AnalysisResult(program, [.. documents.Select(d => d.Tree)], InSourceOrder(diagnostics, documents));
    }

    /// <summary>
    /// Diagnostics in reading order: those without a location first (options, capabilities), then by document
    /// (capabilities, then application, as analyzed) and position. The sort is stable, so diagnostics at the
    /// same position keep the order the pipeline reported them in (lexical, then syntax, then semantics).
    /// </summary>
    private static ImmutableArray<Diagnostic> InSourceOrder(DiagnosticBag diagnostics, ImmutableArray<BindingDocument> documents)
    {
        var documentIndex = new Dictionary<SourceText, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < documents.Length; i++)
        {
            documentIndex[documents[i].Tree.Source] = i;
        }

        return
        [
            .. diagnostics
                .OrderBy(d => d.Location is null ? -1 : documentIndex.GetValueOrDefault(d.Location.Source, int.MaxValue))
                .ThenBy(d => d.Location?.Span.Start ?? -1),
        ];
    }

    /// <summary>A capability is read as the version it was written for, so a program can move to a newer version before it does.</summary>
    private static LanguageVersion ResolvePackageLanguageVersion(
        CapabilityPackage package, LanguageVersion programVersion, DiagnosticBag diagnostics)
    {
        if (package.LanguageVersion is null)
        {
            return programVersion;
        }

        if (LanguageVersion.TryParse(package.LanguageVersion, out var version) && version.IsSupported)
        {
            return version;
        }

        diagnostics.Report(
            DiagnosticDescriptors.UnsupportedCapabilityLanguageVersion,
            null,
            package.Id,
            package.LanguageVersion,
            string.Join(", ", LanguageVersion.Supported));
        return LanguageVersion.Latest;
    }

    private static LanguageVersion ResolveLanguageVersion(string? requested, DiagnosticBag diagnostics)
    {
        if (requested is null)
        {
            return LanguageVersion.Latest;
        }

        if (LanguageVersion.TryParse(requested, out var version) && version.IsSupported)
        {
            return version;
        }

        diagnostics.Report(
            DiagnosticDescriptors.UnsupportedLanguageVersion,
            null,
            requested,
            string.Join(", ", LanguageVersion.Supported));
        return LanguageVersion.Latest;
    }
}
