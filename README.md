# DepIndex

Dependency index for an Azure DevOps organisation. It scans all Git repos, finds the dependencies in
COBOL, DB2, CICS and JCL batch sources and in .NET projects (NuGet packages), links them into one graph and answers:

- **Who uses this?** (`usages`)
- **What does this use?** (`deps`)
- **What must change, rebuild or retest if this changes?** (`impact`)
- **Which versions are in use?** (`versions`)
- **What can the index not see?** (`gaps`)

It has a COBOL/JCL module, a .NET/NuGet module, a local-folder source, an Azure DevOps source, a SQLite store, a CLI
and an MCP endpoint for GitHub Copilot.
The design, the decisions (D1–D35) and the open questions are in [docs/design.md](docs/design.md).

## Quick start

Requires the .NET 10 SDK.

```bash
dotnet test                                   # 129 tests
dotnet run --project src/DepIndex.Cli -- scan --local samples/repos --config samples/depindex.json
dotnet run --project src/DepIndex.Cli -- impact copybook ADDRREC
dotnet run --project src/DepIndex.Cli -- impact dataset PAY.PAYMENT.REPORT --format csv --out impact.csv
dotnet run --project src/DepIndex.Cli -- impact package Newtonsoft.Json
dotnet run --project src/DepIndex.Cli -- versions package Newtonsoft.Json
dotnet run --project src/DepIndex.Cli -- gaps
```

## Scan Azure DevOps

The connector reads through the REST API. It does not clone. Access must be read-only (`Code (Read)`).

```bash
export ADO_TOKEN=$(az account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798 --query accessToken -o tsv)
# or, for a first test only: export ADO_PAT=<read-only PAT>

depindex scan --ado <organization> [--project <project>] --config depindex.json --verbose
```

- The first scan reads every file that a module can parse. Later scans skip repos whose head commit did not change and
  read only files whose Git blob id changed.
- Throttled requests (`429`, `503`) wait for `Retry-After` and try again.
- A failed repo is recorded (`depindex repos`, `depindex gaps`) and tried again on the next scan.
- Repos that disappear from the organisation are deleted from the index.
- Only the default branch is scanned.
- An Entra ID token lasts about one hour. For a long first scan, use a read-only PAT, or plug a refreshing
  provider into `AdoCredential.FromTokenProvider` (for example `Azure.Identity`). An expired credential gives
  HTTP 203; the connector reports it as an authentication failure and the repo is tried again on the next scan.
- After a change to the parser settings in `depindex.json`, run `scan --force`. The parser version contains a hash
  of its settings, so unchanged files are parsed again with the new settings.

To start small, scan one project first, or clone some repos into a folder and use `--local`.

## MCP endpoint (GitHub Copilot)

`src/DepIndex.Mcp` serves the read-only MCP endpoint at `http://localhost:5080/mcp` (HTTP, stateless).
It reads the same index database as the CLI (`--db` or `database` in the config, `--config` for settings).

```bash
dotnet run --project src/DepIndex.Mcp -- --db /tmp/demo.db --config samples/depindex.json
```

The tools are `search`, `usages`, `deps`, `versions`, `impact` and `gaps`. Each calls `IndexQueries`, returns at most
50 rows as text and adds an Azure DevOps link to every file and line when the repo has a web URL (D13, D33).
Set `--urls` or `ASPNETCORE_URLS` to change the address. Version 1 has no authentication (D34); keep the endpoint
inside the company network.

VS Code (GitHub Copilot), `.vscode/mcp.json`:

```json
{
  "servers": {
    "depindex": { "type": "http", "url": "http://localhost:5080/mcp" }
  }
}
```

## Commands

| Command | Purpose |
| --- | --- |
| `scan --local <folder>` / `scan --ado <org>` | Scan phase + link phase. `--force` rescans all repos. `--no-blob-cache` switches the blob cache off (Azure DevOps only). |
| `link` | Rebuild the graph from stored parse results (for example after a change to `sharedRepos`). |
| `search <text> [--kind k]` | Find nodes by name. |
| `usages <kind> <name>` | Direct users. |
| `deps <kind> <name>` | Direct dependencies. |
| `impact <kind> <name> [--format md\|csv\|json] [--out file]` | Impact report with file, line, commit and confidence. |
| `versions <kind> <name>` | Versions in use, newest first, with the users of each version (NuGet packages). |
| `gaps` | Unresolved names, ambiguous and stale edges, failed repos and files. |
| `repos` | Scan state per repo. |
| `kinds` | Node kinds and their impact rules. |

Kinds: `program`, `copybook`, `jcl_job`, `jcl_proc`, `jcl_include`, `db2_table`, `dataset`, `utility`,
`dotnet_project`, `msbuild_props`, `package`, `keyword`, `source_file`. Names ignore case: `newtonsoft.json` and `Newtonsoft.Json` are the same.

## Find words (keywords)

The keyword module finds terms from the config in the content and the path of files, in all repos (D35). Use it for
names that no project file or COBOL statement declares: service names, repo names, SOAP operations, namespaces, method names.

```json
{
  "keywords": {
    "terms": [
      { "name": "AddDocument" },
      { "name": "IGFacade", "aliases": ["IG Facade"], "extensions": [".csproj", ".config", ".vb", ".cs"] }
    ]
  }
}
```

- The search ignores case and matches any part of the text, so `AddDocument` also finds `AddDocuments`. Use a longer name to narrow it.
- A term with `extensions` counts only in those file types. Without it, every file type that is read counts.
- `keywords.extensions` lists the file types that are downloaded (default: code, project, config, service, XML, JSON, YAML, CSV, SQL, Markdown).
  `keywords.ignoredFolders` lists folders that are never read (default: `node_modules`, `bin`, `obj`, `packages`, `.git`).
- Query: `usages keyword AddDocument` (files with the first line), `impact keyword IGFacade`, `search IG --kind keyword`.
  An edge is `inferred` and has `match`, `occurrences` and `in` (`text` or `path`). The index stores no source text.
- A mention does not prove use. A shared assembly can bundle components that an app never calls. Add the call site as a term.
- After a change to `keywords`, run `scan --force`: unchanged repos are skipped otherwise. The first run reads every
  file of the listed types in all repos, so it takes much longer than a scan without keywords. Use `--project` to test on one project first.
- An Azure DevOps scan keeps the content of every blob it reads in a gzip cache next to the database (`<database>.blobs`, D36).
  The first scan fills it. After that, a new or changed term reads files from disk, not from the network. A new file type
  downloads only the blobs that are not cached. Set `blobCache` in the config to move the folder, or use `--no-blob-cache`
  to switch it off. The cache can be deleted at any time; it only holds copies of repo content, so protect it like the repos.

## What the COBOL/JCL module finds

| Source | Statement | Edge |
| --- | --- | --- |
| COBOL | `COPY x [OF lib] [REPLACING …]`, `EXEC SQL INCLUDE x`, `-INC x`, `++INCLUDE x` | program/copybook `includes` copybook |
| COBOL | `CALL 'X'` (static), `CALL WS-X` (resolved through `VALUE`, `88` and `MOVE`) | program `calls` program |
| COBOL | `EXEC CICS LINK/XCTL PROGRAM(…)` | program `calls` program |
| COBOL | `EXEC SQL` `FROM`/`JOIN` vs `INSERT`/`UPDATE`/`DELETE`/`MERGE` | program `reads`/`writes` db2_table |
| JCL | `EXEC PGM=x` | job/proc `runs` program or utility |
| JCL | `EXEC proc`, `EXEC PROC=proc` | job/proc `executes` jcl_proc |
| JCL | `DD DSN=… DISP=…` (`SHR` = read, else write) | job/proc `reads`/`writes` dataset |
| JCL | `SYSTSIN` with `RUN PROGRAM(x)` (DB2 batch via `IKJEFT01`) | job `runs` program |
| JCL | `INCLUDE MEMBER=x` | job/proc `includes` jcl_include |

Also handled: fixed and free format, comment lines, columns 73–80, continuation lines, `*>` comments,
in-stream procs (`PROC`…`PEND`), `SET` and PROC default symbolics, GDG generations and PDS members,
temporary datasets, and files without an extension in folders such as `COPYLIB/` or `PROCLIB/`.

## What the .NET/NuGet module finds

| File | Item | Edge |
| --- | --- | --- |
| `*.csproj`, `*.vbproj`, `*.fsproj` | the project itself, named by its folder (for example `src/Orders.Api`) | defines `dotnet_project` |
| project file | `PackageReference` (`Version` attribute or element, `$(Property)` of the same file, `VersionOverride`) | dotnet_project `references` package |
| project file | `PackageReference` without a version (Central Package Management) | `references` with `central=true` |
| project file | `ProjectReference` | dotnet_project `project_ref` dotnet_project |
| project file | `PackageId`, or `GeneratePackageOnBuild` / `IsPackable` = `true` | package `published_by` dotnet_project |
| `Directory.Packages.props` | `PackageVersion` / `GlobalPackageReference` | msbuild_props `pins` / `references` package |
| `Directory.Build.props/.targets` | `PackageReference` | msbuild_props `references` package |
| `packages.config` | `package` (old .NET Framework projects) | dotnet_project `references` package |
| `packages.lock.json` | direct and transitive packages with the resolved version | `references` with `resolved`, `transitive=true` |

Package ids are stored in lower case. A package change reaches its users, the central files that pin it, projects
that reference those users, and through internal packages (`published_by`) the users of those packages.
The files are read as text: MSBuild and `dotnet restore` never run, and a file with a DTD is refused.

Every edge has **evidence** (repo, path, line, commit) and a **confidence**:
`exact` < `inferred` (one match in another repo) < `dynamic` (data-flow) < `ambiguous` (several matches) < `unresolved`,
plus a `stale` flag when a file stopped parsing and the old result is kept.

## Configuration (`depindex.json`)

See [samples/depindex.json](samples/depindex.json). Main settings:

- `sharedRepos`: repos with shared copybooks/programs, in order of preference.
- `cobol.programExtensions`, `cobol.copybookExtensions`, `cobol.programFolders`, `cobol.copybookFolders`, `cobol.ignoredNames`.
- `jcl.jobExtensions`, `jcl.procExtensions`, `jcl.jobFolders`, `jcl.procFolders`, `jcl.utilityPrograms`.
- `maxParallelRepos` and `maxParallelFilesPerRepo` (requests in flight = both multiplied; lower them when Azure DevOps throttles), `maxFileBytes`, `blobCache`, `database`, `azureDevOps.organization`, `azureDevOps.project`.

## Architecture

```
ISourceConnector ──▶ Indexer (scan: per repo, by blob SHA) ──▶ IIndexStore (files + parse results)
                          │ uses IDependencyParser from IIndexModule
                          ▼
                     Linker (link: names → nodes + edges) ──▶ IIndexStore (graph)
                                                                  │
                                       IndexQueries (search, usages, deps, impact, gaps)
                                                                  │
                                         CLI · MCP (DepIndex.Mcp) now · Web API / UI next
```

| Project | Content |
| --- | --- |
| `src/DepIndex.Core` | Model, plug-in contracts, Indexer, Linker, ImpactAnalyzer, IndexQueries, reports. No package dependencies. |
| `src/DepIndex.Cobol` | `CobolModule`: COBOL and JCL parsers, kinds, impact rules. |
| `src/DepIndex.DotNet` | `DotNetModule`: MSBuild and NuGet lock file parsers, kinds, impact rules. |
| `src/DepIndex.Keywords` | `KeywordsModule`: configured words found in file content and paths. |
| `src/DepIndex.Sources` | `LocalFolderSource`, `AzureDevOpsGitSource`, `AdoRetryHandler`, `AdoCredential`. |
| `src/DepIndex.Storage.Sqlite` | `SqliteIndexStore`. |
| `src/DepIndex.Cli` | `depindex` command line and `depindex.json` loading. |
| `src/DepIndex.Mcp` | ASP.NET Core host for the read-only MCP endpoint at `/mcp` (`search`, `usages`, `deps`, `versions`, `impact`, `gaps`). |
| `tests/DepIndex.Tests` | Unit and end-to-end tests. |
| `samples/` | Six small sample repos (three COBOL/JCL, three .NET) and a config. |

## How to extend

| You want to… | Do this |
| --- | --- |
| Support PL/I, Assembler, npm… | Add a project with an `IIndexModule` (parsers, `NodeKindInfo`, `ImpactRule`s), like `DotNetModule`. Register it in `AppConfig.CreateCatalog()`. Core does not change. |
| Find a new COBOL or JCL statement | Add a test in `tests/DepIndex.Tests/Cobol`, then a method in `CobolParser` or `JclParser`. Increase the parser `Version`, so cached results are parsed again. |
| Read the mainframe (Endevor, ChangeMan, PDS export) | Implement `ISourceConnector`. A folder export already works with `scan --local`. |
| Use PostgreSQL | Implement `IIndexStore` (copy the SQLite SQL; it is plain SQL). |
| Add the web UI or REST API | Build an ASP.NET Core host over `IndexQueries`. Add MCP tools to `DepIndex.Mcp/DepIndexTools.cs`; return at most 50 rows plus a link (decision D13). |
| Change what an impact includes | Change the `ImpactRules` of the module (design section 7). |

## Known limits

- Only the default branch. No pull-request or release-branch view.
- JCL symbolics passed from `EXEC proc,NAME=value` to a cataloged proc are not substituted. The PROC default is used and the edge is
  `inferred`; a symbol without a default appears as `&NAME` in `gaps`.
- Job-to-job order from the scheduler (Control-M, TWS, CA-7) is not read. Jobs are linked through the datasets they share.
- Nested programs in one source file are reported under the first `PROGRAM-ID`.
- .NET: a `$(Property)` version is expanded only from the same file. A version from `Directory.Build.props` or an
  imported file shows as written, for example `$(NewtonsoftVersion)`.
- .NET: a central version is on the `pins` edge of `Directory.Packages.props`; the project edge has `central=true` and
  no version, so `versions` lists it as `unspecified` unless a `packages.lock.json` gives the resolved version.
- .NET: `GlobalPackageReference` and `PackageReference` in `Directory.Build.props` apply to all projects below that folder.
  The index links the package to the props file, not to each project.
- .NET: transitive packages are visible only when the repo commits `packages.lock.json` (open question Q2).
- .NET: a project is named by its folder. Two project files in one folder share one node; a project in the repo root
  is named `.`. A `ProjectReference` resolves only inside its own repo (D31).
- .NET: a package id or `PackageId` with an unknown `$(…)` property is not guessed: the reference is `unresolved`
  (see `gaps`) and no published package is recorded.
- .NET: item `Condition` attributes are ignored, so every item counts; a property with a `Condition` is not used. Old `<Reference HintPath=…>` items are ignored;
  `packages.config` gives those packages. Version ranges are shown as written; there is no range filter yet.
- No Artifacts feed reader, web UI or REST API yet (see design section 9). The MCP endpoint has no authentication in version 1 (D34).
