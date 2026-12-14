# Docs index

| File | When to load | ~Tokens |
| --- | --- | --- |
| `AGENTS.md` | Always (entry point) | 1,200 |
| `.agents/COMMON_MISTAKES.md` | Always, at session start | 850 |
| `.agents/QUICK_START.md` | Always, at session start | 400 |
| `.agents/ARCHITECTURE_MAP.md` | Always, at session start | 1,100 |
| `docs/design.md` | Before any change to behaviour, scope or architecture | 2,900 |
| `README.md` | User-facing commands, config keys, known limits | 2,100 |
| `docs/learnings/testing-patterns.md` | Writing or fixing tests | 550 |
| `docs/learnings/adding-a-module.md` | Adding C#/NuGet, PL/I or another language | 600 |
| `.agents/DOCUMENTATION_MAINTENANCE.md` | After a task, before the commit | 200 |

## Decision tree

- **Fix or extend a COBOL/JCL parser** → `testing-patterns.md`, then `src/DepIndex.Cobol`.
- **Add a language or technology** → `adding-a-module.md`, then `docs/design.md` (decisions D17, D11).
- **Change what an impact report includes** → `docs/design.md` section 7, then `CobolModule.ImpactRules`.
- **Azure DevOps scan problem (403, 203, 429, slow)** → `COMMON_MISTAKES.md` items 12–15, then `src/DepIndex.Sources`.
- **New store, web API or MCP server** → `ARCHITECTURE_MAP.md` "Where new code goes", then `docs/design.md` section 9.
- **Answer an open question (Q1–Q6)** → `docs/design.md` section 10, then record the decision.
