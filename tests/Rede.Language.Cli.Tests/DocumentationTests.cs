using System.Reflection;
using System.Text.RegularExpressions;
using Rede.Language.Diagnostics;

namespace Rede.Language.Cli.Tests;

/// <summary>
/// Keeps the language definition, the feature map, the code and the conformance cases connected: every rule
/// belongs to a feature, and every ID, case and link named in one place exists in the other.
/// </summary>
public partial class DocumentationTests
{
    private static readonly string Root = ConformanceTests.FindRepositoryRoot();
    private static readonly string Grammar = Read(".dev/Language/Grammar.md");
    private static readonly string Semantics = Read(".dev/Language/Semantics.md");
    private static readonly string FeatureMap = Read(".dev/Features/FeatureMap.html");

    [GeneratedRegex(@"\b[GS]-[A-Z]+-\d+\b")]
    private static partial Regex RuleId();

    [GeneratedRegex(@"^### ([GS]-[A-Z]+-\d+)\r?$(.*?)(?=^### |\z)", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex RuleSection();

    [GeneratedRegex(@"\*\*Feature:\*\* \[([LT]\d{3})\]\(\.\./Features/FeatureMap\.html#\1\)")]
    private static partial Regex FeatureLink();

    [GeneratedRegex("""<tr id="([LT]\d{3})">(.*?)</tr>""", RegexOptions.Singleline)]
    private static partial Regex FeatureRow();

    [GeneratedRegex(@"\*\*Conformance:\*\* (.*)")]
    private static partial Regex ConformanceField();

    [GeneratedRegex(@"RL\d{4}")]
    private static partial Regex DiagnosticCode();

    [GeneratedRegex("""\]\(([^)\s]+)\)|(?:href|src)="([^"]+)"|^\[[^\]]+\]: (\S+)""", RegexOptions.Multiline)]
    private static partial Regex Link();

    [GeneratedRegex("""\bid="([^"]+)"|^#+ (.+?)\r?$""", RegexOptions.Multiline)]
    private static partial Regex Anchor();

    [GeneratedRegex(@"[^\w\- ]")]
    private static partial Regex NotInSlug();

    [GeneratedRegex(@"\b[A-Za-z]:[\\/](?!/)|file:/|/home/|\\Users\\", RegexOptions.IgnoreCase)]
    private static partial Regex LocalPath();

    private static string Read(string path) => File.ReadAllText(Path.Combine(Root, path));

    private static string Relative(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    private static Dictionary<string, string> Rules() =>
        RuleSection().Matches(Grammar + "\n" + Semantics).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);

    private static Dictionary<string, string> Features() =>
        FeatureRow().Matches(FeatureMap).ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);

    private static IEnumerable<string> Files(string folder, params string[] extensions) =>
        Directory.EnumerateFiles(Path.Combine(Root, folder), "*", SearchOption.AllDirectories)
            .Where(f => extensions.Contains(Path.GetExtension(f)))
            .Where(f => !Relative(f).Split('/').Any(part => part is "bin" or "obj"));

    private static List<string> Documents() =>
        [Path.Combine(Root, "README.md"), .. Files(".dev", ".md", ".html"), .. Files("tests/conformance", ".md")];

    [Fact]
    public void Every_rule_and_its_feature_name_each_other()
    {
        var rules = Rules();
        var features = Features();
        Assert.NotEmpty(rules);

        var fromRules = rules.Select(r => (Rule: r.Key, Feature: FeatureLink().Match(r.Value).Groups[1].Value));
        var fromMap = features.SelectMany(f => RuleId().Matches(f.Value).Select(m => (Rule: m.Value, Feature: f.Key)).Distinct());

        Assert.Equal(fromMap.Order(), fromRules.Order());
    }

    [Fact]
    public void The_semantics_overview_lists_every_rule_once()
    {
        var overview = Semantics[..Semantics.IndexOf("## Reading a rule", StringComparison.Ordinal)];
        var listed = Regex.Matches(overview, @"^\| \[(S-[A-Z]+-\d+)\]", RegexOptions.Multiline).Select(m => m.Groups[1].Value);

        Assert.Equal(Rules().Keys.Where(id => id.StartsWith('S')).Order(StringComparer.Ordinal), listed.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_rule_named_in_code_or_documents_exists()
    {
        var rules = Rules();
        var unknown =
            from file in Files("src", ".cs").Concat(Files("tests", ".cs", ".rede", ".json", ".md")).Concat(Documents())
            from id in RuleId().Matches(File.ReadAllText(file)).Select(m => m.Value).Distinct()
            where !rules.ContainsKey(id)
            select $"{Relative(file)}: {id}";

        Assert.Empty(unknown);
    }

    [Fact]
    public void Every_conformance_case_named_by_a_rule_exists()
    {
        var missing =
            from rule in Rules()
            from field in ConformanceField().Matches(rule.Value)
            from name in Regex.Matches(field.Groups[1].Value, "`([^`]+)`").Select(m => m.Groups[1].Value)
            where !Directory.Exists(Path.Combine(ConformanceTests.ConformanceDirectory, name))
            select $"{rule.Key}: {name}";

        Assert.Empty(missing);
    }

    [Fact]
    public void Every_diagnostic_is_documented_and_tested()
    {
        // Can't happen until a second language version exists.
        string[] unreachable = ["RL9002"];

        var defined = typeof(DiagnosticDescriptors).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => f.GetValue(null)).OfType<DiagnosticDescriptor>().Select(d => d.Code).ToList();
        Assert.Equal(defined.Distinct(), defined);

        var tested = Codes(Files("tests", ".cs", ".txt"));
        Assert.Empty(defined.Except(tested).Except(unreachable));

        // Language diagnostics are defined by the grammar. The rest are about how the tool is used.
        var language = defined.Where(c => string.CompareOrdinal(c, "RL3000") < 0);
        Assert.Empty(language.Except(DiagnosticCode().Matches(Grammar).Select(m => m.Value)));

        var unknown = Codes(Documents()).Except(defined);
        Assert.Empty(unknown);
    }

    private static HashSet<string> Codes(IEnumerable<string> files) =>
        [.. files.Where(f => Path.GetFileName(f) != "DocumentationTests.cs")
            .SelectMany(f => DiagnosticCode().Matches(File.ReadAllText(f)).Select(m => m.Value))];

    [Fact]
    public void Every_implemented_feature_has_a_page_and_every_page_a_feature()
    {
        var implemented = Features().Where(f => f.Value.Contains(">implemented<", StringComparison.Ordinal)).Select(f => f.Key);
        var pages = Directory.EnumerateFiles(Path.Combine(Root, ".dev/Features"), "*_*.html").Select(f => Path.GetFileName(f)[..4]);

        Assert.Equal(implemented.Order(StringComparer.Ordinal), pages.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Every_issue_has_details_and_every_fixed_issue_names_a_test()
    {
        var record = Read(".dev/Issues/IssueRecord.html");
        var issues = Regex.Matches(record, """<tr id="(I\d{3})">(.*?)</tr>""").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        var details = Regex.Matches(record, """<h3 id="(I\d{3})-details">(.*?)(?=<h3|</section>)""", RegexOptions.Singleline)
            .ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        Assert.NotEmpty(issues);
        Assert.Equal(issues.Keys.Order(StringComparer.Ordinal), details.Keys.Order(StringComparer.Ordinal));

        var tests = string.Concat(Files("tests", ".cs").Select(File.ReadAllText));
        var untested =
            from issue in issues
            where issue.Value.Contains(">fixed<", StringComparison.Ordinal)
            let named = Regex.Match(details[issue.Key], "<b>Test:</b>(.*?)</p>").Groups[1].Value
            let names = Regex.Matches(named, "<code>(.*?)</code>").Select(m => m.Groups[1].Value).ToList()
            where names.Count == 0 || !names.All(n =>
                tests.Contains($" {n}(", StringComparison.Ordinal) || Directory.Exists(Path.Combine(ConformanceTests.ConformanceDirectory, n)))
            select issue.Key;

        Assert.Empty(untested);
    }

    [Fact]
    public void Links_between_documents_work()
    {
        var broken = new List<string>();
        foreach (var document in Documents())
        {
            foreach (Match match in Link().Matches(File.ReadAllText(document)))
            {
                var link = match.Groups.Values.Skip(1).First(g => g.Success).Value;
                if (link.Contains("://", StringComparison.Ordinal))
                {
                    continue;
                }

                var parts = link.Split('#', 2);
                var target = parts[0].Length == 0 ? document : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(document)!, parts[0]));
                if (!ExistsWithExactCase(target) || (parts.Length == 2 && !Anchors(target).Contains(parts[1])))
                {
                    broken.Add($"{Relative(document)}: {link}");
                }
            }
        }

        Assert.Empty(broken);
    }

    /// <summary>GitHub and Linux tell <c>Grammar.md</c> from <c>grammar.md</c>; Windows doesn't. Outside the repository doesn't count.</summary>
    private static bool ExistsWithExactCase(string path)
    {
        var current = Root;
        foreach (var part in Relative(path).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == "..")
            {
                return false;
            }

            if (part == ".")
            {
                continue;
            }

            if (!Directory.EnumerateFileSystemEntries(current).Any(e => Path.GetFileName(e) == part))
            {
                return false;
            }

            current = Path.Combine(current, part);
        }

        return true;
    }

    private static HashSet<string> Anchors(string path) =>
        [.. Anchor().Matches(File.ReadAllText(path)).Select(m => m.Groups[1].Success ? m.Groups[1].Value : Slug(m.Groups[2].Value))];

    /// <summary>The anchor GitHub gives a Markdown heading.</summary>
    private static string Slug(string heading) =>
        NotInSlug().Replace(heading.ToLowerInvariant(), "").Replace(' ', '-');

    [Fact]
    public void Documents_never_refer_to_a_path_on_someones_machine()
    {
        var found =
            from document in Documents()
            from match in LocalPath().Matches(File.ReadAllText(document))
            select $"{Relative(document)}: {match.Value}";

        Assert.Empty(found);
    }

    [Fact]
    public void Projects_depend_only_on_the_layers_below_them()
    {
        Assert.Empty(ReferencesOf("Rede.Language.Contracts"));
        Assert.Equal(["Rede.Language.Contracts"], ReferencesOf("Rede.Language"));
        Assert.Equal(["Rede.Language", "Rede.Language.Contracts"], ReferencesOf("Rede.Language.Cli"));
    }

    private static List<string> ReferencesOf(string project) =>
        [.. Regex.Matches(Read($"src/{project}/{project}.csproj"), """<ProjectReference Include=".*?([^/\\]+)\.csproj" />""")
            .Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal)];
}
