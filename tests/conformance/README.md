# Conformance tests

Each directory here is one **conformance case**: a small Rede project together with the exact output `rede-lang analyze` must produce for it. These cases are the executable form of the language documents in [`.dev/Language/`](../../.dev/Language/README.md). When the Glossary or Grammar Rulebook defines something, a case here shows it working.

`ConformanceTests` (in `tests/Rede.Language.Cli.Tests`) runs every case as part of `dotnet test`.

## Layout

```
tests/conformance/
  _capabilities/            Local stand-ins for externally provided capabilities (directories starting with "_" are not cases)
    console/
      rede.capability.json  Package metadata: id, version, language version, sources
      console.rede          The capability's Rede declarations
  hello-world/              One case
    conformance.json        Status and description
    rede.project.json       An ordinary project manifest
    main.rede               The source
    expected.txt            Expected `rede-lang analyze` output (active cases only)
```

## `conformance.json`

```jsonc
{
  "status": "pending",      // "pending": skipped; "active": output must match expected.txt
  "description": "What this case demonstrates."
}
```

Mark a case **pending** while the language features it needs aren't implemented. It shows up as *skipped* in test results, with its description, so it stays visible.

## Expected output

`expected.txt` is the text output of `rede-lang analyze` run in the case directory: diagnostics in `path(line,col): severity CODE: message` form, the analyzed program printed as a tree, and the error/warning summary. Paths use `/` on every OS, and line endings are normalized.

Don't write `expected.txt` by hand. Generate it, then review it:

```powershell
$env:REDE_UPDATE_EXPECTED = "1"; dotnet test --solution Rede.Language.slnx; Remove-Item Env:REDE_UPDATE_EXPECTED
git diff tests/conformance      # review: this is now the specified behaviour
```

```sh
REDE_UPDATE_EXPECTED=1 dotnet test --solution Rede.Language.slnx
```

This rewrites `expected.txt` for every active case, so check the diff before committing.

You can also run a case directly:

```sh
dotnet run --project src/Rede.Language.Cli -- analyze --project tests/conformance/hello-world
```

## Adding a case

1. Create `tests/conformance/<name>/` with `conformance.json` (`"status": "pending"`), `rede.project.json` and the `.rede` sources.
2. If it needs a capability, add a local stand-in package under `_capabilities/` (in the standalone `rede.capability.json` layout) and reference it from the manifest with `"path"`. Real capabilities are provided by the host; these stand-ins only give the tests the same declarations.
3. Once the implementation supports it, set `"status": "active"`, generate `expected.txt`, and review it.

Write cases for invalid programs too. A case whose `expected.txt` contains the right diagnostics specifies the error behaviour just as precisely.
