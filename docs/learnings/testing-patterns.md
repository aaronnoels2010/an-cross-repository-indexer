# Testing patterns

xUnit, one test project (`tests/DepIndex.Tests`), test first. Tests use the public API only.

## Parser tests: inline source, one behaviour each

```csharp
private static ParseResult Parse(string path, params string[] lines) =>
    new CobolParser().Parse(new SourceFile("repo-a", path, string.Join("\n", lines)));

[Fact]
public void Call_with_a_literal_is_a_static_call()
{
    var result = Parse("src/PAYB010.cbl",
        "000100 PROGRAM-ID. PAYB010.",
        "000300     CALL 'CUSTLKUP' USING WS-CUST.");

    var call = Single(result, MainframeKinds.Calls, "CUSTLKUP");   // ParserAssert.Single
    Assert.Equal(Confidence.Exact, call.Confidence);
}
```

- COBOL lines start with a 6-digit sequence number and the indicator column; keep them ≤ 72 columns.
- JCL lines start with `//`. Use `JclParser` the same way.
- Assert line numbers and attributes (`step`, `dd`, `via`, `verb`) when the behaviour is about them.

## .NET parser tests

`MsBuildParserTests` and `LockFileParserTests` follow the same pattern: inline XML or JSON (C# raw string
literals), the `Single` helper, and assertions on `Attributes` (`version`, `central`, `resolved`, `transitive`).
`DotNetImpactTests` builds a small landscape of several repos with the real parsers and checks the impact walk.

## Core tests: a tiny test module, no real language

`tests/.../Core/TestGraph.cs` defines kinds, impact rules and helpers (`File`, `Defines`, `Ref`).
Build `FileParse` lists, run `Linker.Link`, wrap in `InMemoryGraph`, run `ImpactAnalyzer.AnalyzeAsync`.

## Indexer tests: fake source + real SQLite

- `FakeSource` holds repos in memory, records every `ReadFileAsync` in `Reads` (prove incremental reads),
  and can fail repos (`FailingRepos`, `Failure`).
- `SqliteIndexStore` on a temp file; in `DisposeAsync` call `SqliteConnection.ClearAllPools()` then delete.
- A module with a parser that throws on demand (`FailingModule`) tests stale handling.

## Azure DevOps tests: stub HTTP handler

`StubHandler` routes by URL part, records requests, and can return queued throttles (`Throttles`) or throw
(`Failures`). `AdoRetryHandler` gets a fake delay function, so tests never sleep. Compare URLs with `AbsoluteUri`.

## End-to-end tests: the real CLI on `samples/`

`CliEndToEndTests` runs `CliApp.RunAsync` with `--db` on a temp file and asserts on CSV rows, Markdown rows or
JSON. When you change the samples, update these tests in the same change.
