# Rede language definition

These files are the source of truth for the Rede language. The implementation follows them, not the other way around.

| File | Says | Rule IDs |
|---|---|---|
| [Glossary.md](Glossary.md) | What each word and symbol is | none |
| [Grammar.md](Grammar.md) | How they fit together, and what is rejected | `G-*` |
| [Semantics.md](Semantics.md) | What a program does when it runs | `S-*` |

How each part is built, and what is planned, is in the [feature map](../Features/FeatureMap.html). It lists every rule with the feature it belongs to, and every rule links back to its feature. Code comments, diagnostics and [conformance cases](../../tests/conformance/README.md) name rules by ID, so a search for an ID finds everything about it.

The tests in `tests/Rede.Language.Cli.Tests/DocumentationTests.cs` fail when a rule, feature, conformance case or link named in one place is missing from another.

## Adding to the language

1. Describe the feature in the feature map, and give it the next `L###`.
2. Add its words to the Glossary, its syntax to the Grammar and its behaviour to the Semantics, and list the new rules in the feature map.
3. Add a conformance case with `"status": "pending"`.
4. Implement it, make the case active, and review the output it generates.
5. Rewrite the feature's page to describe what was built.

A mistake in something that already exists goes in the [known issues](../Issues/KnownIssues.html) instead, until it is fixed.

Something that changes what valid programs mean belongs to a new language version (`LanguageVersion.Supported` in `src/Rede.Language/Analysis/LanguageVersion.cs`).
