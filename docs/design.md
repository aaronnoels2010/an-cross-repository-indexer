# DepIndex — Dependency index for an Azure DevOps organisation

Status: design accepted 2026-12-14. Version 0 builds the COBOL and JCL (batch) part.

## 1. Understanding summary

- **What:** A tool that indexes all Git repos (and later Azure Artifacts feeds) of one Azure DevOps
  organisation and builds a dependency graph for COBOL, JCL and C#.
- **Why:** When a dependency changes, the team must know which repos, files, jobs and owners are affected.
- **Dependency kinds:** NuGet packages, COBOL copybooks and subprograms, internal libraries, shared
  contracts (record layouts, DB2 tables, MQ messages, APIs), JCL jobs, procs and datasets.
- **Users:** Architects and release managers (impact report). Developers (web UI and GitHub Copilot in
  VS Code through an MCP server).
- **Scale:** More than 2,000 repos. Incremental scans are mandatory.
- **Non-goals for version 1:** pipeline gate, automatic PRs or work items, mainframe connector,
  per-user repo permissions.

## 2. Assumptions

| Id | Assumption |
| --- | --- |
| A1 | Azure DevOps Git is the first source. A mainframe connector can come later through `ISourceConnector`. |
| A2 | Data is at most 24 hours old (nightly full scan plus incremental scans). |
| A3 | Read-only access (`Code (Read)`, `Packaging (Read)`, `Project and Team (Read)`). Runs in the company network or Azure tenant. |
| A4 | All users see all results. No per-repo permission filter in version 1. |
| A5 | One team owns the tool. |
| A6 | The COBOL is IBM Enterprise COBOL with DB2, CICS and z/OS JCL. |
| A7 | The nightly incremental scan finishes in less than 1 hour. |
| A8 | JCL `DISP` mapping: `SHR` = read; `NEW`, `MOD`, `OLD` = write; no `DISP` = `NEW` (JCL default) = write. `OLD` is exclusive access and some shops use it to read; the report shows `disp=OLD`, and dataset impact follows reads and writes the same way. |

## 3. Risks

| Id | Risk | Mitigation |
| --- | --- | --- |
| R1 | The mainframe can be the master of COBOL source. The Git index then shows old usage. | Every result shows its source, commit and scan date. Add a mainframe connector. |
| R2 | Repos without `packages.lock.json` show direct NuGet dependencies only. | The UI shows this gap. |
| R3 | A4 can show names of restricted repos to other people. | Check before go-live. Add a permission filter later. |
| R4 | Dynamic `CALL` and JCL symbolics hide real dependencies. | Simple data-flow resolution (`VALUE`, `MOVE`, `SET`, PROC defaults). Unresolved items appear in the gaps report. |

## 4. Decision log

| Id | Decision | Alternatives | Reason |
| --- | --- | --- | --- |
| D1 | One graph model for all dependency kinds. | One tool per language. | The impact question crosses language boundaries. |
| D2 | Read Azure Artifacts feeds as well as Git repos. | Repos only. | A feed gives the published versions of internal libraries. |
| D3 | Outputs: impact report and web UI with search. | Pipeline gate, auto PRs. | User choice. The others are non-goals for version 1. |
| D4 | Design for > 2,000 repos: parallel workers, rate-limit handling, incremental scans. | Full clone each night. | Scale. |
| D5 | Expose the index through an MCP server. | Web UI only. | Developers ask in VS Code (GitHub Copilot). |
| D6 | Approach 1: custom crawler, parsers, graph store, web UI, MCP server. | Sourcegraph + SBOM; Code Search only. | Only approach 1 gives versions, COBOL edges and a real impact graph. |
| D7 | Remote MCP endpoint (HTTP) on the central API. | Local stdio server per laptop. | The index is central. |
| D8 | Build in .NET (net10.0). | Python, Node. | The team knows C#. NuGet and MCP C# SDKs exist. |
| D9 | Relational store (PostgreSQL in production), no graph database. | Neo4j, Cosmos Gremlin. | The graph is small. One technology less. |
| D10 | Light tokenizer for COBOL, no full grammar. | ProLeap / ANTLR. | Fast, tolerant to dialects. Revisit if accuracy tests show gaps. |
| D11 | No `dotnet restore` in version 1. | Restore each repo. | Security (MSBuild runs repo code) and speed. |
| D12 | One impact rule per dependency kind. | One generic graph walk. | A generic walk gives too many false positives. |
| D13 | MCP tools are read-only and return at most 50 rows plus a link. | Full lists. | The Copilot context is limited. |
| D14 | A file that does not parse keeps its old edges, marked `stale`. | Delete them. | A missing edge hides an impact. A stale edge shows a known risk. |
| D15 | Version 0 uses SQLite behind `IIndexStore`. PostgreSQL is a second adapter. | PostgreSQL now. | Runs on any computer with no server. The interface keeps the swap cheap. |
| D16 | Two phases: **scan** stores parse results per file; **link** rebuilds all nodes and edges from them. | Resolve during the scan. | A change in repo A can resolve a reference in repo B. A full link is fast (in memory). |
| D17 | Language support is a plug-in **module** (`IIndexModule`): parsers + node kinds + impact rules. | Hard-coded kinds. | Add C#/NuGet, PL/I or a mainframe source without a change in Core. |
| D18 | Node kind `program` is language-neutral (COBOL, PL/I, Assembler, utilities in JCL). | `cobol_program`. | JCL and CICS reference load modules, not languages. |
| D19 | Name resolution: same repo → shared repos (config) → unique global match (`inferred`) → several matches (`ambiguous`, link to all) → `unresolved`. | Same repo only. | Cross-repo calls are common. Ambiguous links are safer than missing links. |
| D20 | File identity uses the Git blob SHA-1 (also for local folders). | Content hash of our own. | Same id as Azure DevOps `objectId`, so incremental scans work for both sources. |
| D21 | A name built from a JCL PROC default is `inferred`, not `exact`. | Exact. | A calling `EXEC proc,NAME=value` can override the default. |
| D22 | A parser version includes a hash of its settings; the parse key includes the full path. | File name only. | A settings change or a folder-based kind must never reuse a wrong cached result. Run `scan --force` after a settings change. |

## 5. Architecture

```
Azure DevOps Git / local folder  ──ISourceConnector──▶  Indexer (scan phase)
                                                          │  per repo, incremental by blob SHA
                                                          ▼
                                        IDependencyParser (from IIndexModule)
                                                          │  ParseResult = definitions + references
                                                          ▼
                                                    IIndexStore (files + parse results)
                                                          │
                                                   Linker (link phase)
                                                          │  resolves names → nodes + edges
                                                          ▼
                                                    IIndexStore (graph)
                                                          │
                                             IndexQueries (search, usages, impact, gaps)
                                                          │
                                       CLI (v0) · Web API / UI (v1) · MCP for Copilot (v1)
```

### Projects

| Project | Content |
| --- | --- |
| `DepIndex.Core` | Domain model, plug-in interfaces, Indexer, Linker, ImpactAnalyzer, IndexQueries, text decoding. No external dependencies. |
| `DepIndex.Cobol` | `CobolModule`: COBOL normalizer and tokenizer, COBOL parser, JCL parser, COBOL/JCL node kinds and impact rules. |
| `DepIndex.Sources` | `LocalFolderSource`, `AzureDevOpsGitSource`, rate-limit handler. |
| `DepIndex.Storage.Sqlite` | `SqliteIndexStore`. |
| `DepIndex.Cli` | Command line: `scan`, `link`, `search`, `usages`, `deps`, `impact`, `gaps`, `repos`, `kinds`. |

## 6. Graph model (COBOL and JCL module)

| Node kind | Scope | Defined by |
| --- | --- | --- |
| `program` | repo | `PROGRAM-ID` in a COBOL source file |
| `copybook` | repo | copybook file name |
| `jcl_job` | repo | `JOB` statement |
| `jcl_proc` | repo | `PROC` statement or proc library member |
| `jcl_include` | repo | include member file name |
| `db2_table` | global | referenced only |
| `dataset` | global | referenced only |
| `utility` | global | referenced only (IEBGENER, SORT, IKJEFT01 …) |

| Edge kind | From → To | Attributes |
| --- | --- | --- |
| `includes` | program/copybook → copybook; job/proc → jcl_include | `via` (copy, sql-include, panvalet), `replacing`, `library` |
| `calls` | program → program | `via` (call, cics-link, cics-xctl), `variable` |
| `reads` / `writes` | program → db2_table; job/proc → dataset | `verb`, `step`, `dd`, `disp` |
| `runs` | job/proc → program/utility | `step`, `via` (pgm, ikjeft01) |
| `executes` | job/proc → jcl_proc | `step` |

Every edge has evidence (repo, path, line, commit) and a confidence:
`exact` < `inferred` < `dynamic` < `ambiguous` < `unresolved`, plus a `stale` flag.

## 7. Impact rules (COBOL and JCL module)

| Changed node | Follow incoming edges | Walk through |
| --- | --- | --- |
| `copybook` | `includes` | `copybook` (nested copybooks) |
| `program`, `utility` | `calls`, `runs`, `executes` | `jcl_proc` (proc → jobs) |
| `jcl_proc` | `executes` | `jcl_proc` |
| `jcl_include` | `includes` | — |
| `db2_table` | `reads`, `writes`, `runs`, `executes` | `program`, `jcl_proc` (shows which batch jobs touch the table) |
| `dataset` | `reads`, `writes`, `executes` | `jcl_proc` |
| other kinds | all | — |

## 8. Build plan for version 0

Behaviours, each built test first:

1. COBOL normalizer: fixed format columns, comments, continuation lines, free format, inline `*>` comments.
2. COBOL parser: `PROGRAM-ID`, `COPY` (with `OF`/`IN`, `REPLACING`, over several lines), `EXEC SQL INCLUDE`,
   `-INC` / `++INCLUDE`, static `CALL`, dynamic `CALL` resolved through `VALUE` and `MOVE`, `EXEC SQL` table
   reads and writes, `EXEC CICS LINK/XCTL`, ignore list (SQLCA …).
3. JCL parser: `JOB`, `EXEC PGM=`, `EXEC proc`, `PROC` with defaults, `SET`, symbolic substitution, `DD DSN`
   with `DISP`, GDG and member suffixes, temporary datasets, `INCLUDE MEMBER=`, in-stream `SYSTSIN`
   `RUN PROGRAM(...)`, utility programs, continuation lines.
4. Linker: name resolution order (D19), global kinds, stale flag.
5. Impact analyzer: rules per kind, cycles, distance.
6. SQLite store: round trip of files, parse results, graph.
7. Indexer: incremental scan by blob SHA, deleted files, parse failure → stale, failed repo, deleted repo.
8. Sources: local folder (Git blob SHA), Azure DevOps REST client with a fake HTTP handler, `429` + `Retry-After`.
9. CLI end to end on `samples/`.

## 9. Next steps (after version 0)

- C#/NuGet module (`DepIndex.DotNet`) and Azure Artifacts feed reader.
- PostgreSQL adapter for `IIndexStore`.
- ASP.NET Core API, web UI and MCP endpoint over `IndexQueries`.
- Owner data (Q4), contract mapping (Q1).

## 10. Open questions

- **Q1:** How does the tool link a COBOL contract to C#? (naming convention, generated code marker, mapping file, fuzzy match)
- **Q2:** Do the C# repos commit `packages.lock.json`?
- **Q3:** Confirm .NET as the build stack (D8).
- **Q4:** Does a catalog or CMDB hold the owner of each repo?
- **Q5:** Is the COBOL master in Git or on the mainframe (Endevor, ChangeMan, PDS)?
- **Q6:** Which job scheduler (Control-M, TWS/IWS, CA-7) holds the job-to-job order? Version 0 shows job → dataset → job links only.
