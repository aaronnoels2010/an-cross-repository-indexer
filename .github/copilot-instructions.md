# GitHub Copilot instructions

Read and follow `AGENTS.md` in the repository root. It is the single source of instructions for all agents.

Short version:

- Load `.agents/COMMON_MISTAKES.md`, `.agents/QUICK_START.md` and `.agents/ARCHITECTURE_MAP.md` first.
- Verify every change with `dotnet test` (warnings are errors).
- Write the test first. Keep `DepIndex.Core` language-free; new languages are a new `IIndexModule`.
- Parsers are pure: never run MSBuild, `dotnet restore` or code from a scanned repo.
- Increase a parser's `Version` when its output changes.
- Never log or print credentials.
- Record behaviour and scope decisions as a new `D` row in `docs/design.md`.
