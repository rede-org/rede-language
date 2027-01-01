namespace Rede.Language.Diagnostics;

/// <summary>
/// Every diagnostic the analyzer can report. Once a version is released, codes are a public contract:
/// never reuse or renumber one. Each code names the grammar rule (.dev/Language/Grammar.md) it enforces.
/// Ranges: RL0xxx lexical, RL1xxx syntax, RL2xxx semantics, RL3xxx capabilities, RL9xxx options.
/// </summary>
public static class DiagnosticDescriptors
{
    private static DiagnosticDescriptor Error(string code, string format) => new(code, DiagnosticSeverity.Error, format);
    private static DiagnosticDescriptor Warning(string code, string format) => new(code, DiagnosticSeverity.Warning, format);

    // ---- RL0xxx: lexical ----
    public static readonly DiagnosticDescriptor UnexpectedCharacter = Error("RL0001", "Unexpected character '{0}'.");
    public static readonly DiagnosticDescriptor UnterminatedString = Error("RL0002", "Unterminated string: a string must close with '\"' on the same line.");   // G-LEX-4
    public static readonly DiagnosticDescriptor InvalidEscapeSequence = Error("RL0003", "Invalid escape sequence '\\{0}'.");                                    // G-LEX-4
    // RL0004 was for a number too large to hold. A Num has no limit now. Don't reuse the code.
    public static readonly DiagnosticDescriptor UnterminatedComment = Error("RL0005", "Unterminated comment: a comment that opens with ` must close with `."); // G-LEX-1
    // RL0006 was for a value in a string, before that was possible. Don't reuse the code.

    // ---- RL1xxx: syntax ----
    public static readonly DiagnosticDescriptor ExpectedToken = Error("RL1001", "Expected {0} but found {1}.");
    public static readonly DiagnosticDescriptor ExpectedDeclaration = Error("RL1002", "Expected a declaration (a name followed by '::') but found {0}.");    // G-PROG-1
    public static readonly DiagnosticDescriptor ExpectedDeclarationKind = Error("RL1003", "Expected 'context', 'record' or 'operation' but found {0}.");    // G-PROG-1
    public static readonly DiagnosticDescriptor ExpectedDataName = Error("RL1004", "Expected a data name or 'itself' but found {0}.");                     // G-DATA-3
    public static readonly DiagnosticDescriptor ExpectedStandInValue = Error("RL1005", "Expected a number, a string, 'True' or 'False' inside '[' and ']' but found {0}.");    // G-DATA-4
    public static readonly DiagnosticDescriptor ExpectedQualification = Error("RL1006", "Expected a qualification (such as 'when initialized'), '?' or '.' but found {0}."); // G-OP-3
    public static readonly DiagnosticDescriptor ExpectedInitialized = Error("RL1007", "Expected 'initialized' or a condition (such as 'count > 0') after 'when' but found {0}."); // G-OP-3
    public static readonly DiagnosticDescriptor ExpectedStatement = Error("RL1008", "Expected a statement ('evaluate', or a name and 'is') but found {0}.");            // G-OP-1
    public static readonly DiagnosticDescriptor ExpectedValue = Error("RL1009", "Expected a value (such as a string, a number or an input context) but found {0}.");                     // G-VAL-1, G-VAL-4
    public static readonly DiagnosticDescriptor ExpectedName = Error("RL1010", "Expected a name but found {0}.");                                          // G-NAME-1
    public static readonly DiagnosticDescriptor ExpectedEvaluationCondition = Error("RL1011", "Expected an evaluation condition after 'operation' (parameters such as '<message>', or 'when initialized') but found {0}."); // G-OP-1

    public static readonly DiagnosticDescriptor ValueTooDeep = Error("RL1012", "This value has more than {0} parts inside each other, which is too many. Work out some of them separately."); // G-VAL-6, G-VAL-7

    public static readonly DiagnosticDescriptor StandInWithValues = Error("RL1013", "A stand-in can't have values in it, since it is the same for every new instance."); // G-DATA-4, G-LEX-5

    public static readonly DiagnosticDescriptor NotACondition = Error("RL1014", "{0} isn't a condition by itself; compare it with '=', '<', '>', '<=' or '>='."); // G-OP-4, G-VAL-10
    public static readonly DiagnosticDescriptor ChainedComparison = Error("RL1015", "Only two values can be compared at a time; compare the rest separately, as in '{0}'."); // G-OP-4, G-VAL-10

    public static readonly DiagnosticDescriptor ExpectedTarget = Error("RL1016", "Expected a name before 'is', with its details if needed, such as 'order(total)'; nothing else can be changed."); // G-IS-1
    public static readonly DiagnosticDescriptor DefaultAfterWhen = Error("RL1017", "'default' is written without 'when'."); // G-OP-8
    public static readonly DiagnosticDescriptor InvalidPhrase = Error("RL1018", "After 'this', a qualifier has words, with commas between them if needed, and then ':', but this is {0}."); // G-QUAL-1, G-QUAL-3
    public static readonly DiagnosticDescriptor QualifierWithoutParameters = Error("RL1019", "This qualifier needs no other values, so nothing is written between ':' and '=>'."); // G-QUAL-1
    public static readonly DiagnosticDescriptor ComparedQualifier = Error("RL1020", "To compare this with '{0}', put it in parentheses."); // G-QUAL-2
    public static readonly DiagnosticDescriptor AmbiguousComma = Error("RL1021", "A comma here can be part of '{0}' or come after a value. Parentheses show which one is meant."); // G-QUAL-3

    // ---- RL2xxx: semantics ----
    public static readonly DiagnosticDescriptor DuplicateName = Error("RL2001", "'{0}' is already declared ({1}).");                                       // G-NAME-1
    public static readonly DiagnosticDescriptor CountMismatch = Error("RL2002", "'{0}' describes {1} type(s){2} but names {3}; types and names must correspond in order."); // G-DATA-3, G-OP-2
    public static readonly DiagnosticDescriptor ContextAsData = Error("RL2003", "'{0}' is a context, and contexts can't be part of other contexts or records."); // G-DATA-2
    public static readonly DiagnosticDescriptor DuplicateItself = Error("RL2004", "'itself' can name only one data value.");                               // G-DATA-3
    public static readonly DiagnosticDescriptor DuplicateValueName = Error("RL2005", "'{0}' is named more than once in '{1}'.");                          // G-DATA-3, G-OP-2
    public static readonly DiagnosticDescriptor InvalidStandIn = Error("RL2006", "'{0}' can't stand in for '{1}', which is {2}.");                        // G-DATA-4
    public static readonly DiagnosticDescriptor RecursiveRecord = Error("RL2007", "Record '{0}' contains itself ({1}).");                                  // G-DATA-2
    public static readonly DiagnosticDescriptor UnknownName = Error("RL2008", "No {0} named '{1}' is declared{2}");                                          // G-NAME-1, G-VAL-2, G-OP-5
    public static readonly DiagnosticDescriptor ContextRequired = Error("RL2009", "'{0}' is {1}, but {2} is required here.");                      // G-OP-2, G-VAL-2
    public static readonly DiagnosticDescriptor NoPrimaryValue = Error("RL2010", "'{0}' has no primary value, so {1}.");                               // G-VAL-2, G-VAL-7
    public static readonly DiagnosticDescriptor PrimaryValueMismatch = Error("RL2011", "{0} can't be used as '{1}', {2}{3}.");  // G-VAL-2
    public static readonly DiagnosticDescriptor EvaluateRequiresContext = Error("RL2012", "Only contexts can be evaluated, but this is {0}{1}."); // G-EVAL-1
    public static readonly DiagnosticDescriptor RepeatedStartupType = Error("RL2013", "'{0}' requires more than one '{1}', so it can't occur 'when initialized'; an application can be started with only one context of each type."); // G-OP-3
    public static readonly DiagnosticDescriptor UnknownInput = Error("RL2014", "'{0}' isn't {1}, or a type{2}");  // G-VAL-4, G-VAL-5, G-IS-2

    public static readonly DiagnosticDescriptor ReservedTypeName = Error("RL2015", "'{0}' is kept for a later number type, so it can't be declared.");  // G-NAME-2
    public static readonly DiagnosticDescriptor ReservedTypeUsed = Error("RL2016", "'{0}' isn't a type yet; use 'Num', which holds any number.");       // G-NAME-2

    public static readonly DiagnosticDescriptor UnknownData = Error("RL2017", "{0} has no data called '{1}'; {2}.");                                     // G-VAL-6

    public static readonly DiagnosticDescriptor OperandMismatch = Error("RL2018", "{0}, but {1} is {2}.");                                                // G-VAL-7, G-LEX-5
    public static readonly DiagnosticDescriptor DivisionByZero = Error("RL2019", "This always divides by zero.");                                       // G-VAL-7

    public static readonly DiagnosticDescriptor NoConversion = Error("RL2020", "{0} can't be converted to '{1}'; only a number or a Bool can be converted, and only to text."); // G-VAL-8
    public static readonly DiagnosticDescriptor NothingToConvert = Error("RL2021", "{0} doesn't need converting to '{1}'; {2}.");                       // G-VAL-8

    public static readonly DiagnosticDescriptor ComparisonMismatch = Error("RL2022", "'{0}' can't compare {1} with {2}; {3}.");                       // G-OP-4

    public static readonly DiagnosticDescriptor ValueCountMismatch = Error("RL2023", "Every name needs one value, and '{{ }}' goes around them only if there are several, but here are {0} name(s) and {1} value(s)."); // G-IS-1
    public static readonly DiagnosticDescriptor MisplacedItself = Error("RL2024", "'itself' as a value is what a name holds before it changes, so it can be used only where one name gets a new value, as in 'count is itself + 1'."); // G-IS-1

    public static readonly DiagnosticDescriptor NameTakenByDeclaration = Error("RL2025", "'{0}' is already the name of {1}, so it can't name a value."); // G-IS-2
    public static readonly DiagnosticDescriptor DuplicateData = Error("RL2026", "'{0}' is given more than once.");                                     // G-VAL-5
    public static readonly DiagnosticDescriptor MisplacedPrimaryValue = Error("RL2027", "Only the first value can go without a name, since it is the primary value; name the others, as in 'Order [5, price[3]]'."); // G-VAL-5
    public static readonly DiagnosticDescriptor UnusedName = Warning("RL2028", "'{0}' is named but never used.");                                       // G-IS-2
    public static readonly DiagnosticDescriptor NameAlreadyGiven = Error("RL2029", "'{0}' is already a name in '{1}', so 'evaluate' can't give it again; change it in a statement of its own, and then evaluate it."); // G-IS-2

    public static readonly DiagnosticDescriptor UnrelatedOperations = Error("RL2030", "'{0}' can't refer to '{1}', since {2}."); // G-OP-5
    public static readonly DiagnosticDescriptor ContradictingOrders = Error("RL2031", "These orders contradict each other: {0}."); // G-OP-5
    public static readonly DiagnosticDescriptor BeyondTheEnd = Error("RL2032", "'{0}' can't come {1} '{2}', which is '{1} all'{3}."); // G-OP-5
    public static readonly DiagnosticDescriptor BothEnds = Error("RL2033", "'{0}' can't be both 'before all' and 'after all'."); // G-OP-5
    public static readonly DiagnosticDescriptor WithAndWithout = Error("RL2034", "'{0}' can't be both 'with' and 'without' '{1}'."); // G-OP-6
    public static readonly DiagnosticDescriptor ParentOfData = Error("RL2035", "'{0}' is {1}, and only an operation can have a parent."); // G-OP-7
    public static readonly DiagnosticDescriptor ChildDecidesItself = Error("RL2036", "'{0}' is a child of '{1}', which decides when it is considered, so it can't {2}."); // G-OP-7
    public static readonly DiagnosticDescriptor RecursiveParent = Error("RL2037", "'{0}' can't be part of itself: '{0}' is a child of {1}."); // G-OP-7
    public static readonly DiagnosticDescriptor SeveralParents = Error("RL2038", "'{0}' can have only one parent."); // G-OP-7
    public static readonly DiagnosticDescriptor DefaultWithoutParent = Error("RL2039", "'{0}' has no parent, and only a child of another operation can be a 'default'."); // G-OP-8
    public static readonly DiagnosticDescriptor SeveralDefaults = Error("RL2040", "'{0}' can have only one default child, which is '{1}' (at {2})."); // G-OP-8
    public static readonly DiagnosticDescriptor DefaultStandsAlone = Error("RL2041", "'{0}' is a default, which occurs whenever no other child did, so nothing else can qualify it. Leave out 'default', or give it a child with this qualification."); // G-OP-8
    public static readonly DiagnosticDescriptor QualifierNotABool = Error("RL2042", "A qualifier is answered with a Bool, but the value of 'this {0}' is {1}."); // G-QUAL-1
    public static readonly DiagnosticDescriptor DuplicateQualifier = Error("RL2043", "'{0}' already has a qualifier '{1}' (at {2})."); // G-QUAL-1
    public static readonly DiagnosticDescriptor RecursiveQualifier = Error("RL2044", "'this {0}' of '{1}' can't use itself: {2}."); // G-QUAL-1
    public static readonly DiagnosticDescriptor UnknownQualifier = Error("RL2045", "{0} has no qualifier '{1}'{2}"); // G-QUAL-2
    public static readonly DiagnosticDescriptor AmbiguousQualifier = Error("RL2046", "This can be read in {0} ways. Put parentheses around the value that is asked about, as in '({1}) {2}'."); // G-QUAL-2
    public static readonly DiagnosticDescriptor MisplacedThis = Error("RL2047", "'this' is what a qualifier or a rule is about, so it can be used only in one of those."); // G-QUAL-1, G-RULE-1
    public static readonly DiagnosticDescriptor RuleOfRecord = Error("RL2048", "'{0}' is a record, and only contexts can have an 'always'. Give one to each context that has such a record."); // G-RULE-1

    // ---- RL3xxx: capabilities ----
    public static readonly DiagnosticDescriptor DuplicateCapability = Error("RL3001", "Capability '{0}' is included more than once.");
    public static readonly DiagnosticDescriptor InvalidCapabilityIdentity = Error("RL3002", "A capability must have a non-empty id and version (got '{0}@{1}').");
    public static readonly DiagnosticDescriptor ReservedCapabilityId = Error("RL3003", "Capability id '{0}' begins with '$', which is reserved for Rede's own origins, such as '$app' for the application.");
    public static readonly DiagnosticDescriptor UnsupportedCapabilityLanguageVersion = Error("RL3004", "Capability '{0}' is written in language version '{1}', which this version of the tool doesn't support. Supported versions: {2}.");

    // ---- RL9xxx: options ----
    public static readonly DiagnosticDescriptor UnsupportedLanguageVersion = Error("RL9001", "Language version '{0}' is not supported. Supported versions: {1}.");
    public static readonly DiagnosticDescriptor FeatureNotAvailable = Error("RL9002", "{0} requires language version {1} or later.");
}
