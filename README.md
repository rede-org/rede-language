# Rede.Language

Rede.Language analyzes programs written in the Rede programming language. Its tool, **`rede-lang`**, reads Rede source and gives other tools two things: diagnostics, and the **analyzed program (IR)**, a description of what the program means that doesn't depend on any target. It never produces executable code.

> **Status:** hello world works from source to output. `rede-lang` analyzes it, [Rede.Compiler](https://github.com/rede-org/rede-compiler) compiles it, and [Rede.Net](https://github.com/rede-org/rede.net) runs it.

## Where to look

| For | Read |
|---|---|
| What exists, what is planned, and how each part works | The [feature map](.dev/Features/FeatureMap.html) (open it in a browser) |
| The language itself | The [definition](.dev/Language/README.md): [Glossary](.dev/Language/Glossary.md), [Grammar](.dev/Language/Grammar.md) and [Execution Semantics](.dev/Language/Semantics.md) |
| What is wrong now | The [known issues](.dev/Issues/KnownIssues.html) |
| Taking your own program from source to output by hand | Rede.Compiler's [walkthrough](https://github.com/rede-org/rede-compiler/blob/main/.dev/Reference/Walkthrough.md) |

## Rede in brief

Rede follows **Contextual Programming**, which is centred on *when* things happen rather than on calls:

- **Contexts** are pure data. Their instances make up a program's state.
- **Operations** are pieces of logic, each with a statement of when it occurs. They are never called. Logic **evaluates** contexts, and the operations that respond to them occur.
- **Capabilities** provide everything outside the language, such as a console or files. They declare contexts and operations in Rede, and each target supplies a **binding** that performs them. Nothing is built in, and no capability is assumed to exist everywhere.

```rede
Output Hello World ::
    operation when initialized?
        evaluate "Hello World!" as Console Message.
```

## How the pieces fit together

```
 Rede source ─┐
              ├─► rede-lang ──► IR (JSON) ──► redec ──► .redebc ──► target runtime ──► output
 capability ──┘   this repo                 Rede.Compiler           such as Rede.Net,
 declarations                                                       with capability bindings
```

- **A development environment**, such as [Reder](https://github.com/lstertz/Reder), installs the tools a project needs, finds its capabilities, and keeps `rede-lang server` running while you edit. Any editor or build system can do the same.
- **[Rede.Compiler](https://github.com/rede-org/rede-compiler)** compiles complete IR to bytecode that doesn't depend on a target.
- **A target runtime**, such as [Rede.Net](https://github.com/rede-org/rede.net) for .NET, runs the bytecode as the Execution Semantics say.

The projects share only documented formats. Each tool runs as a program of its own, so versions can sit side by side.

## Using it

```powershell
./eng/install-local.ps1 -NoAot      # installs it in the shared toolchain folder; omit -NoAot if you have the C++ tools
rede-lang check main.rede           # what is wrong
rede-lang analyze --project .       # the analyzed program
```

The installer doesn't change `PATH`: use the full path that it prints, or add the folder yourself. The [command line](.dev/Features/T003_CommandLine.html) page lists every option and exit code, and the [server](.dev/Features/T004_Server.html) page has the protocol for editors.

## Building and testing

Needs the **.NET 11 SDK** (the version is pinned in `global.json`).

```sh
dotnet build Rede.Language.slnx
dotnet test --solution Rede.Language.slnx
dotnet run --project src/Rede.Language.Cli -- analyze --project tests/conformance/hello-world
```

Warnings are errors, and the build checks code style and banned APIs. A native binary (`./eng/publish.ps1 -Rid win-x64`) also needs the [Native AOT prerequisites](https://aka.ms/nativeaot-prerequisites).

## Repository layout

```
.dev/Language/                  The language definition
.dev/Features/                  The feature map, and a page for each feature
.dev/Issues/                    What is known to be wrong
src/Rede.Language.Contracts/    The JSON formats, with no logic
src/Rede.Language/              The analysis library: no files, no console
src/Rede.Language.Cli/          The rede-lang program: commands, files and the server
tests/                          Unit tests, and conformance cases: projects with their expected output
eng/                            Scripts for packaging, installing and trying the server
```

Dependencies go one way: **Cli to Library to Contracts**.

## Changing the language

The language is defined in [`.dev/Language/`](.dev/Language/README.md) before it is implemented, and its README has the steps. In code, under `src/Rede.Language/`:

| To add | Edit |
|---|---|
| Words and symbols | `Lexing/Token.cs`, `Lexing/Lexer.cs` |
| Structure | `Syntax/SyntaxNodes.cs`, `Syntax/Parser.cs` |
| Meaning and checks | `Semantics/Binder.cs`, `Semantics/Symbols.cs`, `Semantics/RedeType.cs` |
| Something in the IR | `Ir/IrNodes.cs`, `Ir/IrPrinter.cs`, `Export/ContractMapper.cs`, and `IrDtos.cs` in Contracts |
| Diagnostics | `Diagnostics/DiagnosticDescriptors.cs` |
| A language version, or a feature that needs one | `Analysis/LanguageVersion.cs` |

The [conformance cases](tests/conformance/README.md) show what the language does, and every test run checks them.

## License

Copyright (c) 2026 rede-org. Licensed under the [Apache License 2.0 with LLVM Exceptions](LICENSE) (`Apache-2.0 WITH LLVM-exception`).
