# Rede.Language

Rede.Language is the language analysis toolchain for the Rede programming language. It reads Rede source, works out what it means, and hands the result to other tools as diagnostics and a target-independent **analyzed program representation (IR)**. It never produces executable code.

It is used **out of process**. Tools such as Reder (the Semantic Development Environment) and Rede.Compiler do not link this library. Instead they install a specific version of the **`rede-lang` command-line tool** and talk to it through documented commands, JSON formats, and a JSON-RPC server. That lets every Rede project pin the tool version it needs, and lets several versions sit side by side on one machine.

> **Status:** hello world works from source to output: `rede-lang` analyzes it, [Rede.Compiler](https://github.com/rede-org/rede-compiler) compiles it, and [Rede.Net](https://github.com/rede-org/rede.net) runs it with a console binding ([walkthrough](.dev/Handoffs/Hello-World-End-to-End.md)). The language so far has contexts and records, operations with `when initialized`, `evaluate` of one or several contexts, strings and `as`. The [feature map](.dev/Features/FeatureMap.html) lists what exists and what is planned (open it in a browser), and the [language definition](.dev/Language/README.md) is the source of truth.

---

## Contents

1. [Rede in brief](#rede-in-brief)
2. [How the pieces fit together](#how-the-pieces-fit-together)
3. [Repository layout](#repository-layout)
4. [The analysis pipeline](#the-analysis-pipeline)
5. [Capabilities](#capabilities)
6. [The analyzed program (IR)](#the-analyzed-program-ir)
7. [Wire contracts](#wire-contracts)
8. [The `rede-lang` CLI](#the-rede-lang-cli)
9. [The server protocol](#the-server-protocol)
10. [Versioning](#versioning)
11. [Distribution and installation](#distribution-and-installation)
12. [Building and testing](#building-and-testing)
13. [Defining the language](#defining-the-language)
14. [Open design decisions](#open-design-decisions)

---

## Rede in brief

Rede follows **Contextual Programming**, a paradigm centred on *when* things happen rather than on calls:

- **Contexts** are pure data structures. Their instances make up the application's state.
- **Operations** are units of procedural code, each with a **"when"**: a semantic condition on the application's state that prescribes when the operation occurs. Operations are never invoked directly. Procedural code **evaluates** contexts, and operations whose conditions are met occur. Operations can be referenced by identifier to set detailed ordering.
- Operations link together into a dynamic execution graph. **Behaviors** encapsulate operations under some circumstances, and **compositions** encapsulate dynamic sets of contexts.

The language fixes a set of words, symbols and grammatical structures (the Glossary and the Grammar Rulebook). **Everything else, including what other languages build in (console output, UI, files), comes from capabilities**, which declare contexts and operations in Rede. There is no built-in or "standard" layer, and no capability is assumed to exist on every target.

---

## How the pieces fit together

```
          rede.project.json  (languageVersion, toolVersion, sources, capability designations)
                  │
                  ▼
 ┌────────────── Reder ───────────────┐      release-index.json      ┌──── GitHub Releases ────┐
 │ • installs the pinned rede-lang     │ ◄─────────────────────────── │ rede-lang-<ver>-<rid>.*  │
 │ • resolves capability designations  │                              │ release-index.json       │
 │   to packages                       │                              └──────────────────────────┘
 │ • runs `rede-lang server`           │
 │ • builds its semantic model         │
 │ • chooses a target runtime and the  │
 │   capability bindings for it        │
 └─────────────────┬───────────────────┘
                   │ JSON-RPC over stdio: initialize → rede/analyze … → shutdown → exit
                   ▼
 ┌─────────── rede-lang (this repo) ───────────┐
 │ CLI / server  →  RedeAnalyzer                │──► diagnostics + analyzed IR (JSON)
 └──────────────────────────────────────────────┘          │
                                                           ▼
                                         Rede.Compiler ──► .redebc (target-independent bytecode)
                                                           │
                         ┌─────────────────────────────────┼──────────────────────────────┐
                         ▼                                 ▼                              ▼
              Python target runtime              C# target runtime              native target runtime  …
              + capability bindings              + capability bindings          + capability bindings
                  (for Python)                       (for C#)                       (native)
```

- **This repo** builds and publishes `rede-lang`: a single native executable per platform, plus a release index describing every published version. Its output is the **analyzed IR**: what the program *means*, target-independent, rich enough for tools (descriptions, source locations, origins, dependencies) and available even for partial programs.
- **Reder** reads a project's manifest, installs the matching `rede-lang`, resolves the capabilities the project uses, and keeps a server running per project. For a build, it compiles **for a chosen target runtime** with the capability bindings available for that runtime.
- **[Rede.Compiler](https://github.com/rede-org/rede-compiler)** turns complete IR into **`.redebc` bytecode**: a compact, target-independent, executable form. Its format and versioning are Rede.Compiler's. It shares only the documented IR format with this repo; neither project references the other. ([`.dev/Handoffs/Consumers.md`](.dev/Handoffs/Consumers.md) says what it can expect from here.)
- **A target runtime** ([Rede.Net](https://github.com/rede-org/rede.net) for .NET is the first; Python, native and others can follow) is the one required, program-independent piece per target: it runs or translates bytecode, implements the [Execution Semantics](.dev/Language/Semantics.md) (context storage, evaluation, condition matching, ordering), and is the glue between the program and its bindings.
- **Capability bindings** are optional plug-ins written for a target runtime, implementing a capability's external operations on that target. Because bindings exchange only contexts, which are pure data, one runtime could host bindings from several language stacks.

---

## Repository layout

```
Rede.Language.slnx              Solution (src + tests)
global.json                     Pins the .NET 11 SDK; selects Microsoft.Testing.Platform for `dotnet test`
Directory.Build.props           Shared build settings and the tool <Version>
Directory.Packages.props        Central NuGet package versions

.dev/Language/                  THE LANGUAGE DEFINITION (source of truth)
  Glossary.md                   Every word and symbol
  Grammar.md                    Every grammar rule, with IDs, meaning, constraints and examples
  Semantics.md                  What programs do at run time: the contract every target runtime implements
.dev/Features/                  The feature map, and a page for each feature: what it does and how it is built
.dev/Handoffs/                  What consumers can rely on, and hello world end to end
.dev/Issues/                    Reports of problems found from outside

src/
  Rede.Language.Contracts/      Wire formats only (no logic): diagnostics, IR, capability packages,
                                project manifest, tool info, release index, JSON-RPC protocol
  Rede.Language/                The analysis library (no console or file I/O)
    Text/                       SourceText, TextSpan, line/column mapping, SourceLocation
    Diagnostics/                Diagnostic, DiagnosticBag, and the catalogue of diagnostic codes
    Lexing/                     Tokens and the lexer (from Glossary.md and the G-LEX rules)
    Syntax/                     Lossless syntax nodes and the parser (from Grammar.md)
    Capabilities/               CapabilityPackage
    Semantics/                  Types, symbols, scopes, and the whole-program binder
    Ir/                         The analyzed program (IR) model and its text printer
    Analysis/                   RedeAnalyzer (entry point), options, language versions, feature gates
    Export/                     ContractMapper: library model ⇄ wire contracts
  Rede.Language.Cli/            The `rede-lang` executable (Native AOT)
    CliApplication.cs           Commands, output formats, exit codes
    InputLoader.cs              Reads manifests, sources and capability packages from disk
    Server/                     JSON-RPC server and LSP-style message framing

tests/
  Rede.Language.Tests/          Lexer, parser, analyzer, IR contract and serialization tests
  Rede.Language.Cli.Tests/      CLI, server protocol, and conformance test runner
  conformance/                  Conformance cases: Rede projects with their expected analyze output
    _capabilities/              Local stand-ins for externally provided capabilities

eng/
  publish.ps1                   Publishes and packages rede-lang for one platform (Native AOT, or -NoAot)
  update-release-index.ps1      Adds a release to release-index.json
  install-local.ps1             Installs rede-lang locally exactly as Reder would, plus a local release index
  server-smoke.ps1              Drives `rede-lang server --stdio` through a full session, as Reder does

.github/workflows/
  ci.yml                        Build + test (Linux, Windows) and a Native AOT smoke test
  release.yml                   On a v* tag: test, package per platform, update the index, create the release
```

Dependencies only point one way: **Cli → Library → Contracts**. Contracts depends on nothing, so other tools can reference it (or just reimplement the documented JSON) without pulling in any language logic.

---

## The analysis pipeline

`RedeAnalyzer.Analyze(AnalysisInput)` is the library's single entry point. It takes application documents, resolved capability packages and options, and runs these stages:

| Stage | Where | What it does | Diagnostics |
|---|---|---|---|
| Options | `Analysis/` | Resolves the requested language version (`0.1`, `latest`, …). | RL9xxx |
| Capabilities | `Analysis/`, `Capabilities/` | Takes capabilities already resolved by the host. Requires a non-empty id and version and rejects duplicates. Each capability's documents are analyzed with it as their **origin**. | RL3xxx |
| Lexing | `Lexing/` | Turns characters into tokens. | RL0xxx |
| Parsing | `Syntax/` | Builds a syntax tree per document, recovering from errors with "missing" nodes. **Capability documents use the same parser as application code.** | RL1xxx |
| Binding | `Semantics/` | Binds the **whole program at once** (application and capabilities together), since declarations refer to each other across documents and in any order. | RL2xxx |
| Result | `Analysis/` | Returns an `AnalysisResult`: the IR program, syntax trees and all diagnostics. | none |

The binder's passes are documented in `Semantics/Binder.cs`. Implemented: declare every context, record and operation name across the program (one set of names); take each description's types by name matching; bind data names and stand-in defaults; check that no record contains itself; and bind operations (parameters, `when initialized`, `evaluate` of one or several contexts, `as`). Still to come with their grammar rules: capability aliases, conditions, ordering, behaviors and compositions.

Design rules the pipeline follows:

- **Invalid source never throws.** Every stage reports into a `DiagnosticBag` and keeps going. Exceptions mean bugs.
- **There is always a program.** With errors, the program is *partial* (`IsComplete = false`); editors can still use it, compilers must refuse it.
- **No cascades.** The parser reports at most one error per position, and the error type is compatible with everything.
- **Two trees.** The syntax tree records exactly what was written; the IR records what it means.
- **Lossless syntax.** Every character of the source belongs to a token or to **trivia** attached to one: whitespace, line breaks, comments, and text the parser had to skip. `ToFullString()` reproduces the source exactly, so Reder can turn edits of its model back into source without disturbing formatting or comments. Tests check this for handwritten edge cases and thousands of random inputs; every new syntax node must list all its tokens in `DescendantTokens()`.

### Diagnostics

Every diagnostic has a stable **code**, a **severity**, a **message**, and a **location** where one applies. All codes are listed in `src/Rede.Language/Diagnostics/DiagnosticDescriptors.cs`. Once a version is released, codes are a public contract: never reuse or renumber one.

| Range | Area |
|---|---|
| RL0xxx | Lexical |
| RL1xxx | Syntax |
| RL2xxx | Semantics |
| RL3xxx | Capability packages |
| RL9xxx | Options |

In text output, a diagnostic looks like `path(line,col): error RL1002: message`, a format editors and CI systems recognize automatically.

---

## Capabilities

A **capability** is a versioned package of **Rede declarations**: the contexts it provides, and operations, each with its "when", that handle the evaluation of those contexts. A capability's operations have **no bodies** in Rede; they are *external*. Each target's **binding** implements them, for example as a console write in one target or a dialog in a UI target.

That split gives a capability language-level meaning without any built-in layer:

- The **declaration** (in Rede) fixes *when* the operation occurs and *what state it responds to*. The analyzer checks it and Reder sees it.
- The **binding** (outside this repo) fixes *what it does* on a given target. That's opaque to the language.

Because capabilities are written in Rede and parsed by the same parser, **they cannot alter the grammar**. They can only add contexts and operations.

### Capabilities are provided by the host

Capabilities come **entirely from outside** this repository and the language. A capability exists for a project only once it has been **imported** into that project in Reder, much like a package. Everything about packages belongs to Reder and its package ecosystem:

- where capabilities come from, and how they are published, versioned and stored;
- what identities and version numbers look like;
- how a package bundles its bindings for each target;
- any description of what a particular binding does beyond its capability.

**The language's whole contract for a capability** is what it needs to analyze one: an **id**, a **version** and **Rede declaration sources** (`CapabilityPackageDto` in the server protocol). The id and version are **opaque**: they only have to be present, and are compared exactly. The one exception is that an id can't begin with `$`, which marks Rede's own origins (`RL3003`). Document paths are display names only; they may be cache locations or virtual names chosen by Reder. The analyzer never finds, downloads or interprets packages itself.

### Aliases

Source code gives each capability an **alias**, using a construct the Grammar Rulebook will define (planned as L011 in the [feature map](.dev/Features/FeatureMap.html)). The IR records each capability's id, version and alias, and which declarations came from it. That's what Reder and Rede.Compiler need to choose a binding for each capability on a given target, and to check that every capability used has one.

### Standalone use: local package directories

Outside Reder (CI, scripts, the conformance tests), `rede-lang` acts as a minimal stand-in host. It reads capabilities only from **local directories** in a convenience layout:

```
console/
  rede.capability.json
  console.rede
```

```jsonc
// rede.capability.json: a local convenience format, not the capability packaging format
{
  "schemaVersion": 1,
  "id": "rede.console",       // opaque: any non-empty value
  "version": "0.1.0",         // opaque: any non-empty value, compared exactly
  "languageVersion": "0.1",   // recorded, but not used yet (L012 in the feature map)
  "description": "…",
  "sources": ["console.rede"] // files, or directories searched recursively for *.rede
}
```

Such a directory is referenced from a project manifest entry's `path`, or passed with `--capability <directory>`.

---

## The analyzed program (IR)

A Rede program is a **set of declarations**, not a sequence of statements. The IR (`src/Rede.Language/Ir/IrNodes.cs`; wire form in `Contracts/Ir/IrDtos.cs`) reflects that:

| Part | Content |
|---|---|
| `capabilities` | Each included package: id, version, alias |
| `documents` | Each analyzed document and its origin (`$app` or a capability id) |
| `contexts` | Context types: id, name, origin, description, fields (name, type, primary value, effective default, locations), and `dependsOn` (the declarations it refers to) |
| `records` | Record types, in the same shape as contexts |
| `operations` | Id, name, origin, description, parameters (contexts it requires), qualifications (e.g. `whenInitialized`), ordering (`before`/`after`, later), body (statements), `isExternal` (declared by a capability without logic: implemented by bindings), and `dependsOn` |
| `behaviors` | The operations each behavior encapsulates |
| `compositions` | The context types each composition encapsulates |

Operation bodies contain procedural code: so far, `evaluate` statements of string literals treated as contexts with `as`, one or several together (more node kinds such as context instances and field access are defined provisionally). Every declaration has a program-wide **symbol id** `"<origin>:<name>"`, e.g. `rede.console:Text Output` or `$app:Some Int` for the application's own (names may contain spaces), so Reder can relate application code, capability declarations and bindings.

The IR is **provisional**: the concepts are settled, but fields and node kinds will be finalized from the Grammar Rulebook. Changing it incompatibly means bumping `ContractVersions.Ir`. The printed form (used by `analyze` and the conformance tests) looks like this:

This is hello world (book 3.1), from the `hello-world` conformance case, with a stand-in console capability:

```rede
Output Hello World ::
    operation when initialized?
        evaluate "Hello World!" as Console Message.
```

```
program (language 0.1, complete)
  capability rede.console@0.1.0
  document ../_capabilities/console/console.rede (rede.console)
  document main.rede ($app)
  context rede.console:Console Message "a String of text to show in the console"
    field itself : String (primary), default ""
  operation rede.console:Write Console Message "writes a Console Message to the console" (external)
    depends on rede.console:Console Message
    parameter message : rede.console:Console Message
  operation $app:Output Hello World
    depends on rede.console:Console Message
    when initialized
    body
      evaluate
        as rede.console:Console Message
          literal String "Hello World!"
0 error(s), 0 warning(s)
```

*(`Console Message` and `Write Console Message` come from the conformance tests' stand-in capability. The real console capability, including its name, isn't decided and will be provided from outside the language.)*

---

## Wire contracts

Everything that crosses the process boundary is defined in `src/Rede.Language.Contracts` and serialized as JSON. All JSON is camelCase, omits null properties, and accepts comments and trailing commas on input. Serialization is source-generated (`RedeJsonContext`), so it is safe under Native AOT.

| Contract | Type | Used by |
|---|---|---|
| Analysis result | `AnalyzeResultDto` | `check/analyze --format json`, server `rede/analyze` |
| Diagnostic | `DiagnosticDto`, `LocationDto` | Inside analysis results. Offsets are UTF-16; lines and columns are 1-based; ends are exclusive. |
| IR | `IrProgramDto` and nodes | `analyze --emit-ir`, analysis results. Polymorphic nodes have a `"kind"` discriminator. |
| Capability | `CapabilityPackageDto` | Server `rede/analyze`: the language's whole contract for a capability (opaque id, version, Rede sources) |
| Local capability package | `CapabilityPackageManifestDto` | `rede.capability.json`, a standalone-CLI convenience (see [Capabilities](#capabilities)) |
| Project manifest | `ProjectManifestDto` | `rede.project.json`, a standalone-CLI convenience (see below) |
| Tool info | `ToolInfoDto` | `version --json`, server `initialize` |
| Release index | `ReleaseIndexDto` | `release-index.json` (read by Reder) |
| Protocol | `JsonRpc*`, `InitializeParams/Result`, `AnalyzeParams`, `CapabilityPackageDto` | `rede-lang server` |

> **Implementation note:** in contract types, optional properties that have a default must use `{ get; set; } = …`, not `init`. The JSON source generator overwrites `init`-only defaults when a property is missing from the input. A regression test covers this.

### Project manifest (`rede.project.json`)

Reder's own project is the source of truth for a Rede project, including which capabilities have been imported, and Reder passes resolved inputs to the server directly. `rede.project.json` is the minimal project description the **standalone CLI** reads (CI, scripts, conformance tests). Reder may write one so the CLI can analyze the same project, but it doesn't need one itself.

```jsonc
{
  "schemaVersion": 1,
  "languageVersion": "0.1",      // or "latest"; omit for latest
  "toolVersion": "0.1.*",        // exact "0.1.0", wildcard "0.1.*", or "*"
  "sources": ["main.rede"],      // files, or directories searched recursively for *.rede
  "capabilities": [
    { "id": "rede.console", "version": "0.1.0", "path": "../capabilities/console" }  // path: optional
  ]
}
```

Paths are relative to the manifest. A capability entry is a **designation**: an opaque id and version. Its optional `path` points at a local package directory; without one, the standalone CLI can't resolve the entry and says so, because resolution is the host's job. The version must match the package's exactly. `toolVersion` tells Reder which tool to install. `rede-lang` itself only prints a warning when it doesn't match. The matching rules live in `ToolVersionPattern`, so Reder and the CLI agree on them.

---

## The `rede-lang` CLI

The CLI is a thin shell over the library. It reads inputs, calls `RedeAnalyzer`, and formats the results. Its commands, options, output formats and exit codes are a **contract**.

```
rede-lang version [--json]
rede-lang check   [files...] [--project <path>] [--capability <package directory>]...
                  [--lang-version <x.y|latest>] [--format text|json]
rede-lang analyze [same as check] [--emit-ir <out.json>]
rede-lang server  --stdio
rede-lang help
```

| Command | Purpose |
|---|---|
| `version` | Prints the tool version and every supported language, protocol, IR and schema version. `--json` prints `ToolInfoDto`; Reder runs this after installing to confirm what it got. |
| `check` | Analyzes and reports diagnostics only. |
| `analyze` | Analyzes and prints diagnostics plus the IR (a readable tree in text mode, full IR in JSON). `--emit-ir` also writes the IR to a file for Rede.Compiler, creating its folder if needed. |
| `server` | Starts the long-running JSON-RPC server (see below). |

**Inputs.** With no files and no `--project`, the tool uses `rede.project.json` from the current directory. `--project` accepts a manifest file or a directory. Paths in output are relative to the working directory and always use `/`.

**Exit codes**

| Code | Meaning |
|---|---|
| 0 | Success; no errors |
| 1 | Analysis completed and found errors |
| 2 | Usage error, an input file missing or malformed, or an output file that can't be written |
| 3 | Internal error (a bug in the tool) |

---

## The server protocol

`rede-lang server --stdio` is the main integration point for Reder, which keeps one server per open project.

- **Transport:** JSON-RPC 2.0 over stdin/stdout with LSP-style framing (`Content-Length: N\r\n\r\n` followed by N bytes of UTF-8 JSON). stdout carries only protocol messages; logs go to stderr.
- **Lifecycle:**

| Method | Kind | Description |
|---|---|---|
| `initialize` | request | **Must be first.** The client sends `protocolVersions` it supports; the server picks the highest common one and returns it with its `ToolInfoDto`. No overlap gives error `-32001`. |
| `rede/analyze` | request | Params: `documents` (path + text), `capabilities` (resolved packages: id, version, documents), optional `languageVersion`, `includeIr` (default true). Returns `AnalyzeResultDto`. |
| `shutdown` | request | Stops accepting requests; returns `null`. |
| `exit` | notification | Ends the process: exit code 0 if `shutdown` came first, otherwise 1. |

- **Errors:** standard JSON-RPC codes (`-32700`, `-32600`, `-32601`, `-32602`, `-32603`), plus `-32002` not initialized and `-32001` unsupported protocol version.
- The client sends text inline, both application documents and resolved capability package sources. That means the server analyzes unsaved editor buffers, and resolution stays with Reder.

---

## Versioning

These versions are independent of each other:

| Version | Example | Defined in | Changes when |
|---|---|---|---|
| **Tool** | `0.1.0` | `Directory.Build.props` (`<Version>`); releases set it from the git tag | Any release |
| **Language** | `0.1` | `LanguageVersion.Supported`; specified by `.dev/Language/` | The Glossary or Grammar Rulebook changes what programs mean |
| **Protocol** | `1` | `ContractVersions.Protocol` / `SupportedProtocols` | The server protocol changes incompatibly |
| **IR** | `1` | `ContractVersions.Ir` | The serialized IR changes incompatibly |
| **Capability package** | `1` | `ContractVersions.CapabilityPackage` | The local `rede.capability.json` layout changes incompatibly |
| **Project manifest** | `1` | `ContractVersions.ProjectManifest` | `rede.project.json` changes incompatibly |

One `rede-lang` release supports several language versions, chosen with `languageVersion` or `--lang-version`. New language features are registered in `LanguageFeatures` (`Analysis/LanguageVersion.cs`) with the version that introduces them, and the binder's `RequireFeature(...)` reports RL9002 for older targets.

---

## Distribution and installation

### What a release contains

Pushing a tag `vX.Y.Z` runs `.github/workflows/release.yml`, which:

1. Runs the tests.
2. Builds `rede-lang` with **Native AOT** on one runner per platform (`win-x64`, `linux-x64`, `osx-arm64`). Each result is a single native executable with no .NET runtime requirement.
3. Packages each as `rede-lang-X.Y.Z-<rid>.zip` (Windows) or `.tar.gz` (others), with the executable at the archive root (`eng/publish.ps1`).
4. Builds the release entry from the Linux binary's own `version --json` output (`eng/update-release-index.ps1`).
5. Downloads the previous `release-index.json`, adds the new release at the top, and attaches the index and all packages to a new GitHub release. Tags containing `-` are marked as prereleases.

### The release index

`release-index.json` lists every version: its contract versions, its supported language versions, and a download URL and **SHA-256** per platform. A stable URL for the latest index is `https://github.com/rede-org/rede-language/releases/latest/download/release-index.json`.

### How Reder installs a version

1. Read `toolVersion` from `rede.project.json`.
2. Fetch the release index and pick the highest release that matches `toolVersion` and has an asset for the current platform. Skip releases whose protocol versions Reder can't speak.
3. Download the archive, **verify its SHA-256**, and extract it to a per-version directory (e.g. `%LOCALAPPDATA%\Rede\toolchains\rede-lang\0.1.0\`). Versions live side by side.
4. Run `rede-lang version --json` to confirm the installed binary.
5. Start `rede-lang server --stdio` and `initialize`.

---

## Building and testing

Requires the **.NET 11 SDK** (pinned in `global.json`; later 11.0 feature bands are accepted).

```sh
dotnet build Rede.Language.slnx
dotnet test --solution Rede.Language.slnx

# Run the CLI from source
dotnet run --project src/Rede.Language.Cli -- analyze --project tests/conformance/hello-world
dotnet run --project src/Rede.Language.Cli -- version --json
```

Tests use **xUnit v3** on **Microsoft.Testing.Platform**, selected in `global.json`; hence `dotnet test --solution …`. The conformance tests are described in [`tests/conformance/README.md`](tests/conformance/README.md).

Producing a native binary locally (needs the [Native AOT prerequisites](https://aka.ms/nativeaot-prerequisites); on Windows, Visual Studio's *Desktop development with C++* workload):

```powershell
./eng/publish.ps1 -Rid win-x64        # → artifacts/packages/rede-lang-<version>-win-x64.zip
```

To install `rede-lang` locally the way Reder will (per-version toolchain folder, verified, with a local release index Reder can install from), and to exercise the server the way Reder does:

```powershell
./eng/install-local.ps1 -NoAot      # -NoAot: no C++ toolchain needed; omit for Native AOT
./eng/server-smoke.ps1              # initialize → rede/analyze (hello world) → shutdown → exit
```

[`.dev/Handoffs/Hello-World-End-to-End.md`](.dev/Handoffs/Hello-World-End-to-End.md) takes hello world from source to output, with checks for each step.

Native AOT is switched on only for `dotnet publish`. Normal builds and tests don't need the AOT toolchain, but the trimming/AOT analyzers run on every build. Warnings are treated as errors.

---

## Defining the language

The language is defined in [`.dev/Language/`](.dev/Language/README.md) before it is implemented: the [Glossary](.dev/Language/Glossary.md) for words, the [Grammar](.dev/Language/Grammar.md) for structure (rules `G-…`), and the [Execution Semantics](.dev/Language/Semantics.md) for what programs do (rules `S-…`). The [feature map](.dev/Features/FeatureMap.html) ties each rule to the feature that implements it. [Conformance cases](tests/conformance/README.md) show the rules working, and every test run checks them.

Then, in code:

| To implement… | Edit |
|---|---|
| Words and symbols | `Lexing/Token.cs`, `Lexing/Lexer.cs` |
| Grammar rules | `Syntax/SyntaxNodes.cs`, `Syntax/Parser.cs` |
| Names, scopes, aliases | `Semantics/Symbols.cs` |
| Meaning and rules | `Semantics/Binder.cs` (add passes for each new construct) |
| Types | `Semantics/RedeType.cs` |
| The analyzed program | `Ir/IrNodes.cs`, `Ir/IrPrinter.cs`, then `Contracts/Ir/IrDtos.cs` and `Export/ContractMapper.cs` |
| Diagnostics | `Diagnostics/DiagnosticDescriptors.cs` (RL2xxx for semantics) |
| Language versions and feature gates | `Analysis/LanguageVersion.cs` |

---

## Open design decisions

- **Testing and verification:** Rede's structure (operations as guarded actions over explicit context state, every effect through capabilities, scheduling owned by the runtime) suits layered verification, from cheapest to most thorough:
  1. *Graph checks in the analyzer*, always on: conditions that can never hold, unhandled evaluations, ordering cycles, unordered writes to the same context, likely lifecycle leaks, hidden `replaces`/`default` paths.
  2. *Scenario tests asserting on traces*: given active contexts, evaluate a context, then assert which operations ran, in what order, the resulting states, and what each capability was asked to do (capabilities replaced by recording test bindings; traces snapshotted like conformance cases).
  3. *Declared invariants and properties* (always / after / for every), checked throughout every test run, combined with property-based generation of contexts from their declared shapes and defaults. Qualifiers could double as invariants.
  4. *Bounded exploration* (model checking): every interleaving, unspecified ordering and capability result within small limits, checking the declared properties in each state.
  5. *Targeted solver checks* on analyzed conditions: exhaustiveness and exclusivity of operation hierarchies and `default`s.

  Layers 2–4 need a **deterministic reference runtime** (seeded, replayable scheduling, simulated capabilities, full traces). It would also serve as an executable form of the Execution Semantics and as the oracle for checking every target runtime. It belongs beside Rede.Compiler, not in this repo. Rede.Language's part is the property/invariant construct (once designed), the layer-1 graph checks, and possibly the layer-5 solver checks.
- **Canonical form and symbol identity:** whether `.rede` text is the canonical form of a program or Reder's model holds more (layout, annotations, views), and if so where that lives. Related: symbol ids are currently `origin:name`, so a rename changes identity; Reder may need ids that survive renames.
- **The language:** what is planned, and what is still open about it, is in the [feature map](.dev/Features/FeatureMap.html).
- **Binding descriptions:** how a binding tells Reder what it does beyond its capability (e.g. evaluating further contexts). This is Reder's concern. One option is to write such descriptions in Rede too, so `rede-lang` can analyze them like any other declarations.
- **Capability declarations from imports:** whether an imported package always ships Rede declaration source, or Reder sometimes generates it at import time (e.g. by wrapping a foreign library). Either way the contract stays "Rede declaration text"; generation would affect how declarations should be written. Registries, version ranges and dependencies between capabilities are Reder's concern.
- **Partial results and incremental analysis:** what guarantees partial IR gives editors, and incremental document updates in the server. (Incremental *compilation* is already supported by the IR: each declaration lists what it `dependsOn`. Analysis itself stays whole-program, because adding or renaming a declaration can change which names other declarations match.)
- **The runtime–binding contract:** Rede.Net specifies version 0 for C# bindings. A form that doesn't depend on one language, so that a runtime could host bindings from several stacks, is still open. The language keeps it possible by keeping contexts pure data and identifying operations by symbol id.
- **Index hosting:** the index is cumulative and attached to each GitHub release. Prereleases aren't "latest", so a later stable release drops them; a fixed host would avoid that.
- **More platforms** (`linux-arm64`, `osx-x64`, `win-arm64`) and **code signing** of release binaries.

## License

Copyright (c) 2026 rede-org. Licensed under the [Apache License 2.0 with LLVM Exceptions](LICENSE) (`Apache-2.0 WITH LLVM-exception`).
