# Findings from Rede.Compiler integration (2026-12-21)

Found while building Rede.Compiler's first end-to-end path (source → `rede-lang` → IR → `redec` → `.redebc`) and writing its manual walkthrough, using `rede-lang` 0.1.0 as installed by `eng/install-local.ps1`. Hello world and the compiler integration work; these are the problems found on the way.

**Resolved 2026-12-24.** 1 is fixed as suggested, with tests. 2 is fixed in the rewritten [walkthrough](../Handoffs/Hello-World-End-to-End.md). 3 is planned as [L008](../Features/FeatureMap.html#L008). The rest of this file is the report as it was written, so its paths and output are from that day.

| # | Kind | Summary | Severity |
|---|---|---|---|
| 1 | Bug (CLI) | `analyze --emit-ir` crashes with an internal error when the IR file can't be written | Medium |
| 2 | Bug (docs) | The hello-world handoff gives the wrong source location for the `evaluate` | Low |
| 3 | Spec gap | No `Int` literals in statements, so contexts with an `Int` primary value can be declared but never created | Low (for now) |

---

## 1. `analyze --emit-ir` crashes when the IR file can't be written

**Repro** (from `tests/conformance/hello-world`):

```powershell
rede-lang analyze --emit-ir missing\hello.ir.json        # the folder 'missing' doesn't exist
rede-lang analyze --emit-ir C:\Windows\hello.ir.json     # a location the user can't write to
```

**Actual:**
- The analysis output is printed in full, ending `0 error(s), 0 warning(s)`.
- Then comes `internal error: System.IO.DirectoryNotFoundException: Could not find a part of the path '…\missing\hello.ir.json'` (or `UnauthorizedAccessException`) with a full stack trace.
- The exit code is **3** (internal error), and no IR file is written.

**Expected:** a bad output path is an input problem, not an internal error.
- Create the folder, at least for a missing directory, which is the common case. Reder and scripts will naturally write to `out\…`.
- For anything else that can't be written, report one line, `error: can't write the IR to '<path>': <reason>`, and exit with **2** (usage or input error), as the CLI's documented exit codes describe.

**Why it matters:**
- Exit code 3 tells callers such as Reder and CI scripts that the tool itself is broken. They should report a bug rather than a bad path.
- The output is misleading: a clean `0 error(s)` summary followed by a crash.
- Rede.Compiler's walkthrough currently has to tell people to create the folder first.

**Cause:** `src/Rede.Language.Cli/CliApplication.cs`, in `Analyze`. `File.WriteAllText(environment.ResolvePath(irPath), json)` runs with no directory creation and no I/O handling, so the exception reaches the catch-all in `RunAsync`, which prints `internal error` and returns 3.

**Suggested fix:**

```csharp
if (parsed.GetValue("--emit-ir") is { } irPath)
{
    var path = environment.ResolvePath(irPath);
    var json = JsonSerializer.Serialize(ContractMapper.ToDto(result.Program), RedeJson.Indented.IrProgramDto);
    try
    {
        if (Path.GetDirectoryName(Path.GetFullPath(path)) is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllText(path, json);
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
        throw new CliUsageException($"can't write the IR to '{irPath}': {ex.Message}");   // exit code 2
    }
}
```

Consider also writing the IR **before** printing the summary, or printing the write error after it with a clear prefix, so the output doesn't end in a success line followed by an error. The same check is worth doing for any other option that writes files.

**Tests to add** (`tests/Rede.Language.Cli.Tests`):
- `--emit-ir` into a folder that doesn't exist yet: exit 0, and the file exists with the expected IR.
- `--emit-ir` into a path that can't be created (for example, beneath an existing *file*): exit 2, a one-line error naming the path, and no stack trace.

---

## 2. Hello-world handoff: wrong location for the `evaluate`

**Where:** `docs/handoffs/Hello-World-End-to-End.md`, step 5 ("Rede.Compiler: IR → `.redebc`"):

> debug information mapping each to its symbol id and source location (e.g. the `evaluate` at `main.rede(3,9)`).

**Actual:** the conformance case's `tests/conformance/hello-world/main.rede` starts with a comment line and a blank line, so the IR (and therefore the compiled debug information) places the `evaluate` at **`main.rede(5,9)`**. `(3,9)` would be right only for the three-line program shown at the top of the handoff. Anyone checking the compiler's output against the handoff sees a mismatch that isn't a bug.

**Fix:** say `main.rede(5,9)` and mention that the conformance file has a leading comment. Or refer to "the `evaluate`'s line and column in `main.rede`" without a number.

---

## 3. No `Int` literals in statements (spec gap, by design so far)

**What happens:**

```rede
Score :: Int : context itself[0].
Output Number :: operation when initialized?
    evaluate 7 as Score.
```

gives `RL1009: Expected a value (such as a string) but found '7'.`

**Why it's this way:** G-VAL-1 defines `literal = STRING ;`, so this is the specified behavior, not an implementation bug. But:

- `Int` is a built-in type with defaults and stand-ins (`itself[0]` is accepted, RL2006 checks it). So a context with an `Int` primary value can be declared, yet nothing can ever create one with `as`. The `as` route (G-VAL-2, RL2010/RL2011) only ever succeeds for `String` primary values.
- The message reads oddly to a user: `7` *is* a value to them. It's just not one the language accepts yet.

**Suggestions:**
1. Decide whether integer literals (an optional `-` and decimal digits, matching the canonical form the IR already uses for `Int` defaults) belong in language 0.1's G-VAL-1. If so, the IR needs no new shape (`IrLiteral` with `"type": "Int"`), and Rede.Compiler already compiles and validates `Int` constants.
2. Until then, make RL1009 more specific when the token is a number. For example: `Number literals aren't supported yet; only string literals can be used as values (G-VAL-1).`
3. Either way, list it under the Grammar Rulebook's open items, so it's clear the gap is known.

---

## Not issues (checked)

- `--emit-ir` writes the IR even when analysis has errors (`isComplete: false`). That's intended: the partial IR is for editors, and Rede.Compiler refuses it (`RC0003`).
- The server route (`rede-lang server --stdio`, `rede/analyze`) and the CLI route give IR that compiles to byte-identical bytecode when the same relative document paths are sent. Rede.Compiler's `eng/reder-standin.ps1` checks this.
