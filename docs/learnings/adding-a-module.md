# Adding a module

A module adds a language or technology without a change in Core (decision D17). `src/DepIndex.DotNet` is the
worked example: read `DotNetModule.cs` first. Steps, each test first:

1. **Project.** `dotnet new classlib -n DepIndex.<Name> -o src/DepIndex.<Name> -f net10.0`, reference
   `DepIndex.Core`, add it to `DepIndex.slnx`, and reference it from `DepIndex.Cli` and `DepIndex.Tests`.
2. **Decisions first.** Add `D` rows to `docs/design.md`: node names, global or repo-scoped kinds, which file
   defines a node, how names are normalized. The .NET module needed D23–D28 before code.
3. **Kinds.** A static class like `DotNetKinds`. A kind is **global** when its name is unique in the organisation
   (`package`, `db2_table`); otherwise it is repo-scoped and one file defines it.
4. **Parsers.** `IDependencyParser`: `CanParse(path)` from the path only; `Parse` is pure (no I/O, no build, D11).
   - One file defines a node; other files may only reference from it. Example: the `.csproj` defines the
     `dotnet_project`; `packages.config` and `packages.lock.json` only add references (D24).
   - Normalize names to one case (node ids are case-sensitive).
   - A parser that must read files that another parser reads too (for example a text search) goes in
     `SupplementaryParsers`, not in `Parsers`: only the first matching `Parsers` entry reads a file (D35).
   - A reference you cannot resolve gets `Confidence.Unresolved`, so the linker does not guess a node in
     another repo (see `MsBuildParser.ProjectEdge`).
   - Untrusted XML: DTD prohibited, no resolver (`MsBuildParser.Load`).
   - Line numbers in JSON: use `Utf8JsonReader.TokenStartIndex` (`LockFileParser`), not a text search.
5. **Versions.** If the module knows versions, set the edge attributes `version` (as written) and/or `resolved`
   (what a build used). The generic `versions` query then works (D29).
6. **Impact rules.** One `ImpactRule` per changed kind: which incoming edges to follow and which kinds to walk
   through. Test them with the real parsers + `Linker.Link` + `ImpactAnalyzer` (`DotNetImpactTests`).
7. **Register.** Add the module in `AppConfig.CreateCatalog()`; add an options section to `AppConfig` only when
   users need settings (then include an options fingerprint in the parser `Version`, as `CobolParser` does).
8. **Samples and end-to-end test.** Add small repos under `samples/repos/`; update the scan counts in
   `CliEndToEndTests.Scan_parses_all_sample_files`.
9. **Docs.** README tables and known limits, `docs/design.md` graph model and impact rules,
   `.agents/ARCHITECTURE_MAP.md`.
