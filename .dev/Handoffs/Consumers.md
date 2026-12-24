# Rede.Language, for its consumers

What a compiler, runtime or editor can rely on from Rede.Language. Current as of 2026-12-24. Where this and the [language definition](../Language/README.md) disagree, the definition wins.

## What it provides

`rede-lang` answers *what a program means*: it parses, resolves names, checks types and rules, works out defaults, and writes the **analyzed IR** and diagnostics. Consumers never parse Rede or repeat its checks. The projects share only documented formats.

| Consumer | Uses |
|---|---|
| [Rede.Compiler](https://github.com/rede-org/rede-compiler) | The IR, which it compiles to `.redebc` bytecode. The bytecode format is specified there. |
| [Rede.Net](https://github.com/rede-org/rede.net) and other runtimes | The [Execution Semantics](../Language/Semantics.md), which they must follow exactly. The contract with bindings is specified there. |
| [Reder](https://github.com/lstertz/Reder) | The server, diagnostics and IR, and the release index to install versions from |

## Getting the IR

- `rede-lang analyze <files or --project dir> --emit-ir out.ir.json` writes it, creating the folder if needed. The exit code is 0 only without errors.
- `rede/analyze` in `rede-lang server --stdio` returns the same IR with the diagnostics.
- The shapes are the C# types in `src/Rede.Language.Contracts/Ir/IrDtos.cs`.

## Rules for reading it

- **Check `irVersion`** (now `1`) first, and refuse versions you don't know.
- **Compile only complete programs.** With `isComplete: false`, the program had errors, and the IR is for editors.
- **Refuse a `kind` you don't know**, with a clear error. New kinds can appear without a new IR version.
- **Symbol ids** are `<origin>:<name>`. The origin is `$app` for the application, or a capability's id. A capability id never begins with `$`, and may contain `:`. A name may contain spaces and never contains `:`. Treat ids as opaque where possible, and otherwise split at the last `:`. A rename changes the id.
- **`dependsOn`** lists the declarations each declaration refers to. After a change, analyze the whole program again, and recompile a declaration only if it, or something it depends on, changed.
- **Order** within one evaluation or at startup is unspecified ([S-ORD-1](../Language/Semantics.md#s-ord-1)), but must be repeatable. The order of operations in the IR has no meaning.

## What it contains

| Part | State |
|---|---|
| `capabilities`, `documents` | Produced. A capability's `alias` stays empty until source can give one. |
| `contexts`, `records` with fields, defaults and locations | Produced |
| `operations` with parameters, `whenInitialized`, `isExternal` and a body | Produced |
| Bodies: `evaluate` of `as` over a `String` literal | Produced |
| Bodies: `evaluate` of an `operable`, several contexts together ([S-EVAL-2](../Language/Semantics.md#s-eval-2)) | Produced since 2026-12-24. The compiler and runtime need to add support. |
| `ordering`, `behaviors`, `compositions`, and context instances and field access in bodies | Shapes exist but are provisional, and nothing produces them yet |

The [feature map](../Features/FeatureMap.html) says what is planned next.
