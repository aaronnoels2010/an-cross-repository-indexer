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
| D23 | The .NET module reads `*.csproj`, `*.vbproj`, `*.fsproj`, `Directory.Packages.props`, `Directory.Build.props/.targets`, `packages.config` and `packages.lock.json` as text. XML DTDs are prohibited. | Run MSBuild or `dotnet restore`. | D11 (no repo code runs) and XXE safety. |
| D24 | A .NET project node (`dotnet_project`) is named by its **folder**, for example `src/Orders.Api`. | Name by file name or full file path. | A parser sees one file. The `.csproj`, `packages.config` and `packages.lock.json` of one folder must join on the same node. |
| D25 | Package ids are stored in lower case. | Keep the spelling of each file. | NuGet ids ignore case; mixed spellings must not split one package into several nodes. |
| D26 | Versions are attributes on `references` edges (`version`, `resolved`, `framework`, `transitive`), not nodes. A `versions` command groups them. | `package_version` nodes. | Simpler graph; the landscape question is a grouping. Version-range filters are a next step. |
| D27 | `Directory.Packages.props` is its own node (`msbuild_props`) with `pins` edges. A `.csproj` with a central version gets `central=true`; `$(Property)` versions are resolved inside the same file only. | Resolve versions across files. | Parsers see one file. The impact report lists the props file with its version, which answers "what to change". |
| D28 | An internal package links to its project with `package --published_by--> dotnet_project`, only when the project sets `PackageId`, `GeneratePackageOnBuild=true` or `IsPackable=true`. | Every class library publishes a package. | The impact walks from a package through its users to the packages they publish and their users. Explicit settings avoid false packages. Azure Artifacts feeds (D2) can confirm later. |
| D29 | The `versions` query is generic: the version of an edge is its `resolved` attribute, else its `version` attribute. One row per user and version, newest first. | A NuGet-specific query. | Core stays language-free (D17); any module that sets these attributes gets the query. |
| D30 | The CLI keeps names as typed; the store matches names without case. | Upper-case every name. | Package ids and project folders are not upper case; mainframe names still match. |
| D31 | A node kind can be **repo-local** (`NodeKindInfo.RepoLocal`). A reference to it resolves only in its own repo; otherwise it is `unresolved`. `dotnet_project` is repo-local. The linker matches names without case. | D19 order for all kinds. | A ProjectReference never points to another repo. Generic folder names (`src/Core`, `.`) would give false inferred edges across 2,000 repos. |
| D32 | Packaging refinements to D28: `IsPackable=false` wins over `PackageId` and `GeneratePackageOnBuild`; a property with a `Condition` is ignored; `$(MSBuildProjectName)` is known; a package id with any other unknown `$(…)` gives a parse warning and no `published_by` edge; a package reference with an unknown `$(…)` id is `unresolved`. | Keep the text as a package id. | A package is a global node: a false id such as `$(companyprefix).a` would merge unrelated repos. |
| D33 | The MCP endpoint is its own ASP.NET Core project (`DepIndex.Mcp`) with `ModelContextProtocol.AspNetCore` 2.4.1 and the stateless HTTP transport at `/mcp` (default `http://localhost:5080`). Six read-only tools (`search`, `usages`, `deps`, `versions`, `impact`, `gaps`) map to `IndexQueries`, cap output at 50 rows and add Azure DevOps file links with `ImpactReportWriter.FileLink`. | Put the MCP server in the CLI process (stdio) or in the future combined API host. | D7 needs one central HTTP endpoint. The stateless transport keeps no session state to lose on restart. The future web API can move into the same host. |
| D34 | The MCP endpoint has no authentication in version 1. It binds to localhost by default and runs inside the company network (A3, A4). | Token or SSO check from day one. | A4 gives all users all results. Add SSO or API authentication with the REST API and web UI (R3). |
| D35 | A **keyword module** (`DepIndex.Keywords`) finds terms from the config (`keywords.terms`) as text in file content or file path. A term has a name, optional aliases and optional file extensions. A hit is an edge `source_file --mentions--> keyword` with confidence `inferred` and the attributes `match`, `occurrences`, `in`. Only the first line of a file is recorded; no source text is stored. Core gets **supplementary parsers** (`IIndexModule.SupplementaryParsers`): a file is read by the first matching parser and by every matching supplementary parser, joined in a combined parser (id and version are joined too). The module reads only listed extensions and never `node_modules`, `bin`, `obj`, `packages`, `.git`. | Full-text search (FTS5) with no graph; a second parser list per module; one parser per file with keywords inside the .NET parser; edge per line; store the matching line. | The impact question "who uses this name" crosses file types, and a `.csproj` is already read by the MSBuild parser. Supplementary parsers add that without a language rule in Core (D17). A text match is weak, so it is `inferred` and does not enter `gaps`. The first line and a count keep the index small and keep secrets in config files out of it. A new or changed term list needs `scan --force` (D22). |
| D36 | A **blob cache** (`BlobCachingSource` in `DepIndex.Sources`) wraps the Azure DevOps connector. It keeps the content of each blob read as one gzip file per blob SHA in a folder (default `<database>.blobs`, config `blobCache`, off with `--no-blob-cache`). Blobs over `maxFileBytes` and non-hexadecimal ids are not stored. A damaged or unwritable entry falls back to the connector. | Re-read all files from Azure DevOps after each term change; FTS5 over all file text; a batch blob download (zip) only. | Terms are not known upfront and each change needs every listed file again (D35), which costs about one request per file. A blob SHA never changes, so a cached copy is always valid. A term change then costs disk reads and parsing, not requests. The cache holds repo source text, unlike the index (D35): it sits on the machine that runs the scan, outside the database, and must be protected like the repos (R3, A4). Batch download can still speed up the first fill. |
| D37 | The keyword parser searches **all spellings of all terms in one pass** (`SearchValues<string>`, ignore case) and then assigns each hit to the terms whose spelling starts there. The result is the same as before: per term the first line, the matched text, and the number of places of all spellings (places of one spelling do not overlap). The parser `Version` does not change. | One `IndexOf` per spelling (cost grows with the number of terms); a regular expression with alternation; a hand-written Aho-Corasick automaton. | The term list grows, and most files hold no term. One pass makes the cost of a file almost independent of the number of terms. A check on random text with 198 terms gave equal results and about 70 times less time on a 1 MB file with no hit. `SearchValues` is part of .NET and needs no package. |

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
| `DepIndex.DotNet` | `DotNetModule`: MSBuild parser (project, props, packages.config), NuGet lock file parser, .NET node kinds and impact rules. |
| `DepIndex.Keywords` | `KeywordsModule`: configured terms found in file content and paths (D35). |
| `DepIndex.Sources` | `LocalFolderSource`, `AzureDevOpsGitSource`, rate-limit handler. |
| `DepIndex.Storage.Sqlite` | `SqliteIndexStore`. |
| `DepIndex.Cli` | Command line: `scan`, `link`, `search`, `usages`, `deps`, `versions`, `impact`, `gaps`, `repos`, `kinds`. |
| `DepIndex.Mcp` | ASP.NET Core host with the read-only MCP tools at `/mcp` (D33). |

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

## 6b. Graph model (.NET module)

| Node kind | Scope | Defined by |
| --- | --- | --- |
| `dotnet_project` | repo | a `*.csproj`, `*.vbproj` or `*.fsproj`; the name is its folder (D24) |
| `msbuild_props` | repo | `Directory.Packages.props`, `Directory.Build.props/.targets`; the name is its path |
| `package` | global | referenced only; lower-case id (D25) |

| Edge kind | From → To | Attributes |
| --- | --- | --- |
| `references` | dotnet_project/msbuild_props → package | `version`, `central`, `versionOverride`, `framework`, `resolved`, `requested`, `transitive` |
| `pins` | msbuild_props → package | `version` |
| `project_ref` | dotnet_project → dotnet_project | — (repo-local, D31: a path outside the repo, an absolute path or a `$(…)` path is `unresolved`) |
| `published_by` | package → dotnet_project | — (D28) |

## 7b. Impact rules (.NET module)

| Changed node | Follow incoming edges | Walk through |
| --- | --- | --- |
| `package` | `references`, `pins`, `project_ref`, `published_by` | `dotnet_project`, `package` (users → their projects → their packages → users) |
| `dotnet_project` | `references`, `project_ref`, `published_by` | `dotnet_project`, `package` |

## 6c. Graph model and impact rule (keyword module)

| Node kind | Scope | Defined by |
| --- | --- | --- |
| `keyword` | global | referenced only; the name is the term as written in the config |
| `source_file` | repo | a file that holds a term; the name is its path |

| Edge kind | From → To | Attributes |
| --- | --- | --- |
| `mentions` | source_file → keyword | `match` (spelling in the file), `occurrences`, `in` (`text` or `path`) |

A `keyword` change follows incoming `mentions` edges and stops at the files. A mention alone does not prove use: a shared
assembly can bundle components that an app never calls. Add the call site (for example a method name) as a term too.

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

## 8b. Build plan for the .NET module (built)

1. MSBuild project files: `PackageReference` (attribute and child `Version`), `$(Property)` from the same file,
   central versions and `VersionOverride`, `ProjectReference` paths, old-style namespaces.
2. Packaging: `PackageId`, `GeneratePackageOnBuild`, `IsPackable` → `published_by`.
3. `Directory.Packages.props` (`PackageVersion` → `pins`, `GlobalPackageReference` → `references`).
4. `packages.config` and `packages.lock.json` (direct and transitive, resolved versions).
5. Safety: a DTD in a project file fails the parse.
6. Impact rules for `package` and `dotnet_project`; `versions` query; sample repos and end-to-end tests.

## 9. Next steps (after version 0)

- Azure Artifacts feed reader (published versions of internal packages, D2).
- .NET: version-range filters (`NuGet.Versioning`), properties from `Directory.Build.props`, central version per project.
- PostgreSQL adapter for `IIndexStore`.
- ASP.NET Core API and web UI over `IndexQueries`.
- Owner data (Q4), contract mapping (Q1).

## 10. Open questions

- **Q1:** How does the tool link a COBOL contract to C#? (naming convention, generated code marker, mapping file, fuzzy match)
- **Q2:** Do the C# repos commit `packages.lock.json`? (The .NET module uses lock files when they exist; without them only direct packages are visible.)
- **Q3:** Confirm .NET as the build stack (D8).
- **Q4:** Does a catalog or CMDB hold the owner of each repo?
- **Q5:** Is the COBOL master in Git or on the mainframe (Endevor, ChangeMan, PDS)?
- **Q6:** Which job scheduler (Control-M, TWS/IWS, CA-7) holds the job-to-job order? Version 0 shows job → dataset → job links only.
