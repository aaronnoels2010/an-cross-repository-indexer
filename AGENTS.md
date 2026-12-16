# DepIndex — agent guide

DepIndex indexes all Git repos of one Azure DevOps organisation (2,000+ repos) and builds one dependency graph,
so a team can see who uses a copybook, program, DB2 table, dataset or NuGet package, which versions are in use,
and what an update affects. Modules: COBOL, DB2, CICS and z/OS JCL batches; .NET projects with NuGet packages.
An MCP endpoint for GitHub Copilot is in `src/DepIndex.Mcp`. PostgreSQL, an Azure Artifacts reader and a web UI
are the next steps. .NET 10, no external services needed for development.

This file is the single source of instructions for every AI agent (Claude Code, GitHub Copilot, others).

## Session start protocol

Load these at session start (~2,700 tokens in total):

1. `.agents/COMMON_MISTAKES.md` — read first; every item cost time before.
2. `.agents/QUICK_START.md` — commands.
3. `.agents/ARCHITECTURE_MAP.md` — where code lives and where new code goes.

Then load task-specific docs through `docs/INDEX.md`. Load `docs/design.md` (~4,200 tokens) before any change
to behaviour, architecture or scope: it holds decisions D1–D37, assumptions, risks and open questions Q1–Q6.

## Verify command

```bash
dotnet test
```

All tests must pass before you say work is done. The build treats warnings as errors.

## Quick start

```bash
dotnet test
dotnet run --project src/DepIndex.Cli -- scan --local samples/repos --config samples/depindex.json --db /tmp/demo.db
dotnet run --project src/DepIndex.Cli -- impact copybook ADDRREC --db /tmp/demo.db
```

More commands: `.agents/QUICK_START.md`.

## How the tool works (one paragraph)

**Scan:** an `ISourceConnector` lists repos and files (with Git blob ids); the `Indexer` reads only new or changed
files and asks the first matching `IDependencyParser` for definitions and references; results are stored per file.
**Link:** the `Linker` resolves every reference (same repo → shared repos → unique match elsewhere = inferred →
several = ambiguous → none = unresolved node) and replaces the graph. **Query:** `IndexQueries` serves search,
usages, deps, versions, impact (per-kind `ImpactRule`) and gaps to the CLI and to the MCP tools in `DepIndex.Mcp`,
and later to the web API.

## Architecture quick reference

| Path | Purpose |
| --- | --- |
| `src/DepIndex.Core` | Model, plug-in contracts, Indexer, Linker, ImpactAnalyzer, IndexQueries, reports. No package dependencies. |
| `src/DepIndex.Cobol` | `CobolModule`: COBOL + JCL parsers, node kinds, impact rules. |
| `src/DepIndex.DotNet` | `DotNetModule`: MSBuild + NuGet lock file parsers, node kinds, impact rules. |
| `src/DepIndex.Keywords` | `KeywordsModule`: configured words found in file content and paths (`keyword`, `source_file`, `mentions`; D35). |
| `src/DepIndex.Sources` | Azure DevOps REST connector, local folder connector, retry handler, credentials. |
| `src/DepIndex.Storage.Sqlite` | `SqliteIndexStore` (the only store today). |
| `src/DepIndex.Cli` | `depindex` CLI and `depindex.json` config; `AppConfig.CreateCatalog()` registers modules. |
| `src/DepIndex.Mcp` | ASP.NET Core host for the read-only MCP endpoint at `/mcp` (D33). |
| `tests/DepIndex.Tests` | Unit, integration and end-to-end tests. |
| `samples/` | Six sample repos (COBOL/JCL and .NET) and a config, used by the end-to-end tests. |
| `docs/design.md` | Design, decision log, open questions. |

Details: `.agents/ARCHITECTURE_MAP.md`.

## Rules

1. **Test first.** Write a failing test, then the smallest code that passes, then refactor. One behaviour per cycle.
2. **Core stays language-free.** New languages or technologies are a new `IIndexModule` project. Do not add
   COBOL, JCL or NuGet knowledge to `DepIndex.Core`.
3. **Parsers are pure.** No I/O, no network, no build. Never run `dotnet restore`, MSBuild or any code from a
   scanned repo (decision D11).
4. **Change the parser `Version` when its output changes.** Otherwise the parse cache reuses old results.
5. **Every edge keeps evidence** (repo, path, line, commit) and an honest `Confidence`. Prefer an `unresolved`
   or `ambiguous` edge over a missing edge: a missing edge hides impact.
6. **Never log or print credentials.** Errors show URL paths only, never query strings or headers.
7. **Record decisions.** A change to behaviour or scope gets a new `D` row in `docs/design.md` (decision,
   alternatives, reason). Answered open questions move from section 10 into the decision log.
8. **Update the docs with the code.** README command table, `.agents/` files and this file stay true.

## Code style

- File-scoped namespaces, records for data, primary constructors, `Async` suffix and a `CancellationToken` on
  every async method.
- Mainframe names are upper case; NuGet package ids are lower case. A parser normalizes every name it emits, because
  node ids are case-sensitive. Queries ignore case.
- Comments explain WHY, not WHAT. Decision ids (`D14`) in comments point to `docs/design.md`.
- Tests read like specifications: `Copybook_change_reaches_nested_copybooks_and_their_programs_but_not_callers`.

## Documentation navigation

- Known mistakes → `.agents/COMMON_MISTAKES.md`
- Commands → `.agents/QUICK_START.md`
- File map and where to add code → `.agents/ARCHITECTURE_MAP.md`
- All docs with token sizes → `docs/INDEX.md`
- Design and decisions → `docs/design.md`
- How to keep these docs current → `.agents/DOCUMENTATION_MAINTENANCE.md`
