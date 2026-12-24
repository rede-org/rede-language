# Hello world, end to end

How hello world gets from source to output, what each piece passes to the next, and how to check each step. Current as of 2026-12-24.

```rede
Output Hello World ::
    operation when initialized?
        evaluate "Hello World!" as Console Message.
```

## The pieces

```
main.rede ──► rede-lang ──► IR (JSON) ──► redec ──► .redebc ──► target runtime ──► Hello World!
                 ▲                                                    ▲
        capability declarations                             capability binding
```

| Piece | Where | What it does | State |
|---|---|---|---|
| Rede.Language | [rede-org/rede-language](https://github.com/rede-org/rede-language) | `rede-lang` checks the source and writes the analyzed IR | Works |
| Rede.Compiler | [rede-org/rede-compiler](https://github.com/rede-org/rede-compiler) | `redec` compiles complete IR to `.redebc` bytecode | Works |
| Rede.Net | [rede-org/rede.net](https://github.com/rede-org/rede.net) | `rede-net` runs bytecode on .NET, with C# bindings | Works |
| Console capability and binding | The stand-in `rede.console` 0.1.0 and its binding come with Rede.Net's local install | Declares `Console Message`, and prints it | Works. The real capability isn't designed yet. |
| Reder | [lstertz/Reder](https://github.com/lstertz/Reder) | Finds the installed tools and runs them for a project | Choosing the tools and running a project from the editor are planned |

Every piece is installed separately under `%LOCALAPPDATA%\Rede` (`~/.local/share/rede` elsewhere), and versions sit side by side. They share only documented formats. None references another's code.

## Running it

Run each repository's `./eng/install-local.ps1` once (here, add `-NoAot` unless you have the C++ toolchain). Then, from this repository's root:

```powershell
$rede = "$env:LOCALAPPDATA\Rede"
& "$rede\toolchains\rede-lang\0.1.0\rede-lang.exe" analyze --project tests\conformance\hello-world --emit-ir artifacts\hello.ir.json
& "$rede\toolchains\redec\0.1.0\redec.exe" compile artifacts\hello.ir.json -o artifacts\hello.redebc
& "$rede\runtimes\rede.net\0.1.0\rede-net.exe" run artifacts\hello.redebc "$rede\bindings\rede.net.console\0.1.0"
```

The last command prints `Hello World!`. All three exit with code 0.

## Checking each step

**1. Analysis.** The output matches `tests/conformance/hello-world/expected.txt`. The IR has:

- the context `rede.console:Console Message`, with one primary `String` value;
- the external operation `rede.console:Write Console Message`, which requires a `Console Message`;
- the operation `$app:Output Hello World`, qualified `whenInitialized`, whose body evaluates `"Hello World!"` as a `Console Message`.

Mistakes to try, each of which should give exactly one error:

| Change | Error |
|---|---|
| Misspell `Console message` | `RL2008` at the name |
| Remove the capability from `rede.project.json` | `RL2008`, since nothing declares `Console Message` |
| Leave out `as Console Message` | `RL2012` |
| Leave out `when initialized` | `RL1011` |

**2. Compilation.** `redec dump artifacts\hello.redebc` lists the same three items. The body is `push`, `as`, `evaluate`, and the `evaluate` maps to `main.rede(5,9)` (the conformance case begins with a comment). Compiling twice gives identical bytes. IR with `isComplete: false` is refused.

**3. Running.** `rede-net run … --trace` shows `Output Hello World` occurring, the evaluation, and `Write Console Message` occurring inside it. Without the binding folder, the run stops with an error that names the operation ([S-ERR-1](../Language/Semantics.md#s-err-1)).

**4. The server.** Reder uses `rede-lang server --stdio` instead of the command line. `./eng/server-smoke.ps1` runs a whole session the way Reder does, and is a reference for its messages.

## Troubleshooting

- **Native AOT publish fails** with "Platform linker not found" or `vswhere` errors: install Visual Studio's *Desktop development with C++* workload, or use `-NoAot`.
- **"Message is missing a valid Content-Length header"** from the server: the client wrote something before the header, such as a log line.
- **Windows PowerShell can't parse a Rede JSON file:** Rede's JSON files allow `//` comments, which its `ConvertFrom-Json` doesn't. PowerShell 7 does.
