# Docs index

| File | When to load | ~Tokens |
| --- | --- | --- |
| `AGENTS.md` | Always (entry point) | 1,300 |
| `.agents/COMMON_MISTAKES.md` | Always, at session start | 1,000 |
| `.agents/QUICK_START.md` | Always, at session start | 400 |
| `.agents/ARCHITECTURE_MAP.md` | Always, at session start | 1,300 |
| `docs/design.md` | Before any change to behaviour, scope or architecture | 4,200 |
| `README.md` | User-facing commands, config keys, known limits | 3,300 |
| `docs/learnings/testing-patterns.md` | Writing or fixing tests | 600 |
| `docs/learnings/adding-a-module.md` | Adding PL/I, npm or another language; changing the .NET module | 600 |
| `.agents/DOCUMENTATION_MAINTENANCE.md` | After a task, before the commit | 200 |
| `.github/agents/discovery.agent.md` | Running or changing the Exit IG Discovery Agent (a consumer of the MCP tools) | 5,200 |

## Decision tree

- **Fix or extend a COBOL/JCL parser** → `testing-patterns.md`, then `src/DepIndex.Cobol`.
- **Fix or extend the .NET/NuGet parsers** → `testing-patterns.md`, then `src/DepIndex.DotNet` and `docs/design.md` sections 6b, 7b.
- **Add a language or technology** → `adding-a-module.md`, then `docs/design.md` (decisions D17, D11).
- **Find a word (service name, repo name, method) in many repos** → README "Find words"; `docs/design.md` D35, section 6c; `src/DepIndex.Keywords`.
- **Change what an impact report includes** → `docs/design.md` section 7, then `CobolModule.ImpactRules`.
- **Azure DevOps scan problem (403, 203, 429, slow)** → `COMMON_MISTAKES.md` items 15–18, then `src/DepIndex.Sources`.
- **New store, web API or MCP tool** → `ARCHITECTURE_MAP.md` "Where new code goes", then `docs/design.md` sections 9 and 4 (D33, D34).
- **Answer an open question (Q1–Q6)** → `docs/design.md` section 10, then record the decision.
