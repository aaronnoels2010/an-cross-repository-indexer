# Architecture map

```
src/
  DepIndex.Core/                      no package dependencies
    Model/Kinds.cs                    NodeKind, EdgeKind, Confidence, ToLabel()
    Model/Graph.cs                    Node, Edge, Evidence, NodeIds (id format)
    Parsing/ParseModel.cs             SourceFile, SymbolDefinition, SymbolReference, ParseResult, IDependencyParser
    Modules/IIndexModule.cs           IIndexModule, NodeKindInfo (global or repo-scoped), ImpactRule
    Modules/ModuleCatalog.cs          all modules combined; ParserFor(path) = first parser + supplementary parsers; IsGlobal(kind), RuleFor(kind)
    Modules/CompositeParser.cs        runs several parsers on one file; joins results, ids and versions (D35)
    Sources/ISourceConnector.cs       RepoRef, FileEntry, RepoSnapshot, ISourceConnector
    Sources/GitBlob.cs                Git blob SHA-1 (same as Azure DevOps objectId)
    Storage/IIndexStore.cs            RepoState, RepoStatus, FileRecord, FileStatus, IIndexStore
    Graph/IGraphReader.cs             read API every store implements
    Graph/InMemoryGraph.cs            IGraphReader in memory (tests)
    Graph/ImpactAnalyzer.cs           breadth-first walk with the rule of the changed node's kind
    Linking/Linker.cs                 parse results → nodes + edges; RebuildAsync(store, …)
    Indexer.cs                        scan phase + link; IndexerOptions, ScanSummary
    Queries/IndexQueries.cs           the one query API (CLI, MCP now; web API later)
    Reporting/ImpactReportWriter.cs   Markdown, CSV, JSON
    Text/TextDecoder.cs, Hashing.cs   UTF-8 → EBCDIC (IBM-037) → Windows-1252; SHA-256 helper
  DepIndex.Cobol/
    CobolModule.cs                    parsers + kinds + impact rules (design section 7)
    MainframeKinds.cs                 program, copybook, jcl_job, jcl_proc, jcl_include, db2_table, dataset, utility
    CobolParser.cs                    COPY, CALL, EXEC SQL, EXEC CICS
    Lexing/                           CobolNormalizer (columns, comments, continuation), Tokenizer,
                                      VariableValues (dynamic CALL), SqlTables (reads/writes)
    JclParser.cs                      JOB, EXEC, DD, PROC/PEND, SET, INCLUDE, SYSTSIN
    Jcl/                              JclStatementReader (fields, continuation, in-stream data), JclOperands
    CobolOptions.cs, JclOptions.cs    extensions, folders, ignored names, utilities (config)
  DepIndex.DotNet/
    DotNetModule.cs                   parsers + kinds + impact rules (design section 7b)
    DotNetKinds.cs                    dotnet_project, msbuild_props, package; references, pins, project_ref, published_by
    MsBuildParser.cs                  *.csproj/vbproj/fsproj, Directory.Packages.props, Directory.Build.*, packages.config
    LockFileParser.cs                 packages.lock.json (resolved and transitive versions)
  DepIndex.Keywords/
    KeywordsModule.cs                 supplementary parser + kinds keyword, source_file + impact rule (D35)
    KeywordParser.cs                  configured terms found in file content and path in one pass (D37); first line + count per term
    KeywordOptions.cs                 terms (name, aliases, extensions), file types, ignored folders (config "keywords")
    KeywordKinds.cs                   keyword, source_file, mentions, attribute names
  DepIndex.Sources/
    AzureDevOpsGitSource.cs           list repos → refs (head) → items (tree) → blobs (content)
    AdoRetryHandler.cs                429/5xx/connection retry with Retry-After
    AdoCredential.cs                  PAT, bearer token, token provider
    LocalFolderSource.cs              each sub folder is a repo
    BlobCachingSource.cs              gzip cache of blob content by SHA around any connector (D36)
  DepIndex.Storage.Sqlite/
    SqliteIndexStore.cs               tables repos, files (parse JSON), nodes, edges
  DepIndex.Cli/
    CliApp.cs                         commands; exit 0 ok, 1 nothing found/failed, 2 usage error
    AppConfig.cs                      depindex.json; CreateCatalog() registers modules
  DepIndex.Mcp/
    Program.cs                        entry point: McpHost.StartAsync(args)
    McpHost.cs                        ASP.NET Core host, DI, stateless MCP at /mcp (D33)
    DepIndexTools.cs                  read-only tools over IndexQueries, 50-row cap, evidence links
tests/DepIndex.Tests/
  Cobol/                              parser and classification tests
  DotNet/                             MSBuild and lock file parsers; impact through the real linker
  Core/                               Linker, ImpactAnalyzer, Indexer (with FakeSource + real SQLite)
  Sources/                            local folder, Azure DevOps (StubHandler)
  Cli/                                end to end on samples/
  Mcp/                                tools over samples; real server + MCP client test
```

## Where new code goes

| Change | Place |
| --- | --- |
| New MSBuild item or NuGet file | Test in `tests/.../DotNet/`, code in `MsBuildParser.cs` / `LockFileParser.cs`. Increase `Version`. |
| New COBOL or JCL statement | Test in `tests/.../Cobol/`, code in `CobolParser.cs` / `JclParser.cs` or `Lexing/`, `Jcl/`. Increase `Version`. |
| New language (PL/I, npm, Java) | New project `src/DepIndex.<Name>` with an `IIndexModule`; register in `AppConfig.CreateCatalog()`. See `docs/learnings/adding-a-module.md`. |
| New impact behaviour | `ImpactRules` of the module. Not in `ImpactAnalyzer`. |
| New word to find (service name, repo name, method) | A term in `keywords.terms` of `depindex.json`; no code. Then `scan --force` (fast after the first scan: blob cache, D36). |
| A parser that must also read files of another parser | `IIndexModule.SupplementaryParsers` (D35), like `KeywordsModule`. |
| New source (mainframe, Artifacts feed) | `ISourceConnector` in `DepIndex.Sources` (or a new project); wire it in `CliApp.CreateSource`. |
| New store (PostgreSQL) | New project implementing `IIndexStore`; reuse the SQL of `SqliteIndexStore`. |
| New query or front end (web API, MCP) | Add the query to `IndexQueries`; the front end only calls `IndexQueries`. |
| New MCP tool | Add a `[McpServerTool]` method in `DepIndex.Mcp/DepIndexTools.cs`; call `IndexQueries`, cap rows at 50 and add `ImpactReportWriter.FileLink` (D13). |
| New setting | Options class of the module, or `AppConfig`; document it in `README.md`. |

## Data flow

```
ISourceConnector → Indexer (per repo, by blob SHA) → IDependencyParser → IIndexStore.files
                 → Linker.RebuildAsync → IIndexStore.nodes/edges → IndexQueries → CLI / MCP / web
```
