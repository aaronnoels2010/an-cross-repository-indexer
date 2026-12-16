# Common mistakes

Each item happened or nearly happened during the build of version 0. Read all of them before you change code.

## Parsers and the parse cache

1. **Output changed, `Version` not changed.** The parse key is `parser id | Version | blob SHA | path`. If you
   change what a parser emits but keep `Version`, unchanged files keep their old results. Increase the number
   before the dot in `CobolParser.Version` / `JclParser.Version` (the part after the dot is the settings hash).
2. **Settings changed, no `--force`.** Unchanged repos are skipped by head commit. After a change to
   `depindex.json` parser settings or `keywords`, run `scan --force`; after a change to `sharedRepos` only, run `link`.
3. **COBOL test lines longer than 72 columns.** Fixed format cuts columns 73–80. A test with a long line fails
   in a confusing way (`PA` instead of `PAY.LINES`). Split the line.
4. **Names in lower case.** Node ids are case-sensitive in the graph. Upper-case every mainframe name in a parser.
5. **COBOL statements inside `EXEC SQL` / `EXEC CICS`.** The main token loop must skip to `END-EXEC`; otherwise
   `EXEC SQL CALL proc` looks like a COBOL `CALL`. SQL `--` comments must be removed before table extraction.
6. **`FOR UPDATE OF col` is not a write.** Keep `FOR` + `UPDATE` and `OF` handling in `SqlTables`.
7. **JCL PROC defaults are not facts.** A caller can override them, so names built from them are `inferred`.

8. **Package ids in mixed case.** `Newtonsoft.Json` and `newtonsoft.json` must be one node: the .NET parsers
   lower-case every package id (D25).
9. **A second definition of a .NET project.** Only the project file defines `dotnet_project`. `packages.config`
   and `packages.lock.json` only add references from the project of their folder (D24).
10. **XML with a DTD.** Load MSBuild XML only through `MsBuildParser.Load` (DTD prohibited, no resolver). Never
   use `XDocument.Parse` on repo content.

## Core and storage

11. **Language knowledge in Core.** Node kinds, edge kinds and impact rules belong to a module
   (`IIndexModule`), never to `DepIndex.Core`.
12. **Deleting edges for a broken file.** A file that stops parsing keeps its old result as `stale` (D14).
   An emptied repo or deleted repo must remove its files, or the graph keeps ghosts.
13. **Catching `OperationCanceledException` to mean "user cancelled".** An `HttpClient` timeout is also a
    `TaskCanceledException`. Use `when (!cancellationToken.IsCancellationRequested)` so one slow repo fails alone.
14. **Status strings in SQL.** Use `nameof(FileStatus.Parsed)` and the `RepoStatus` enum, not literals.

## Azure DevOps

15. **HTTP 203 is not success.** Azure DevOps answers a bad or expired credential with 203 and an HTML sign-in
    page. The connector throws on 203 and on non-JSON answers; keep it that way.
16. **The refs `filter` is a prefix match.** `heads/main` also returns `heads/main-old`. Match the full ref name.
17. **Entra tokens expire after about one hour.** Use a PAT or `AdoCredential.FromTokenProvider` for long scans.
18. **Too many requests in flight.** Requests = `maxParallelRepos × maxParallelFilesPerRepo`. Lower them when
    `429` responses are frequent; the retry handler obeys `Retry-After`.

## Tests and tooling

19. **Blocking on tasks in tests.** xUnit analyzer `xUnit1031` fails the build on `.Result`. Use `async Task` tests.
20. **Comparing URLs with `Uri.ToString()`.** It unescapes characters. Use `AbsoluteUri`.
21. **Deleting a SQLite file while pooled connections are open.** Call `SqliteConnection.ClearAllPools()` first.
22. **Primary constructor parameter captured and also used in an initializer** gives `CS9124` (warnings are
    errors). A property initializer cannot read an instance field (`CS0236`); use the parameter.
23. **zsh does not split `$CMD` into words.** Use a shell function, for example `R() { dotnet run --project src/DepIndex.Cli -- "$@"; }`.
