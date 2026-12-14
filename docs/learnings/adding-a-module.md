# Adding a module (example: C#/NuGet)

A module adds a language or technology without a change in Core (decision D17). Steps, each test first:

1. **Project.** `dotnet new classlib -n DepIndex.DotNet -o src/DepIndex.DotNet -f net10.0`, reference
   `DepIndex.Core`, add it to `DepIndex.slnx` and to the test project.
2. **Kinds.** A static class like `MainframeKinds`:
   - node kinds: `csproj` (repo-scoped), `package` (global), `package_version` (global)
   - edge kinds: `references` (csproj → package, attributes `version`, `resolved`, `condition`),
     `project_ref` (csproj → csproj), `publishes` (repo/csproj → package)
3. **Parser.** `IDependencyParser` with `CanParse` on `.csproj`, `Directory.Packages.props`, `packages.config`,
   `packages.lock.json`. Read the XML/JSON as text; never run MSBuild or `dotnet restore` (D11).
   Central Package Management: the version lives in the nearest `Directory.Packages.props`, which is a
   different file. Emit the reference with `version` unresolved and let a link-time step or the CPM file's
   own definitions supply it; decide this in `docs/design.md` before you build it.
4. **Impact rules.** For example `new(Package, Follow: [References, Publishes], WalkThrough: [Csproj])` so a
   package change reaches projects, and through `project_ref` and published packages the consumers.
5. **Module class.**

   ```csharp
   public sealed class DotNetModule(DotNetOptions? options = null) : IIndexModule
   {
       public string Name => "dotnet";
       public IReadOnlyList<IDependencyParser> Parsers { get; } = [new MsBuildParser(options)];
       public IReadOnlyList<NodeKindInfo> NodeKinds { get; } = [/* csproj, package, package_version */];
       public IReadOnlyList<ImpactRule> ImpactRules { get; } = [/* package, csproj */];
   }
   ```

6. **Register.** `AppConfig.CreateCatalog()` → `new([new CobolModule(Cobol, Jcl), new DotNetModule(DotNet)])`,
   and add a `DotNet` options section to `AppConfig`.
7. **Samples and end-to-end test.** Add a small C# repo under `samples/repos/` and a CLI test.
8. **Docs.** README tables, `.agents/ARCHITECTURE_MAP.md`, a `D` row in `docs/design.md`.

Version comparison: use the `NuGet.Versioning` package for ranges such as `[1.0,2.0)` (design part 4).
Open question Q2 (are `packages.lock.json` files committed?) decides whether transitive versions are visible.
