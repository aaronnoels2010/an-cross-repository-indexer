# Quick start

## Build and test

```bash
dotnet build
dotnet test
dotnet test --filter "FullyQualifiedName~JclParserTests"          # one test class
dotnet test --filter "FullyQualifiedName~Cursor_for_update"         # one test
```

## Run the CLI on the samples

```bash
R() { dotnet run --project src/DepIndex.Cli -- "$@" --db /tmp/demo.db; }
R scan --local samples/repos --config samples/depindex.json
R impact copybook ADDRREC
R impact db2_table CUST.CUSTOMER --format csv
R impact dataset PAY.PAYMENT.REPORT --format json --out /tmp/impact.json
R impact package Newtonsoft.Json
R versions package Newtonsoft.Json
R deps dotnet_project src/Orders.Api
R usages copybook CUSTREC
R usages keyword AddDocument                 # needs "keywords" in the config (README "Find words")
R deps jcl_job PAYNIGHT
R search PAY --kind program
R gaps
R repos
R kinds
R link
```

## Scan Azure DevOps

```bash
export ADO_TOKEN=$(az account get-access-token --resource 499b84ac-1321-427f-aa17-267ca6975798 --query accessToken -o tsv)
# or: export ADO_PAT=<read-only PAT with Code (Read)>
R scan --ado <organization> --project <project> --verbose
R scan --ado <organization> --force          # after a parser settings or "keywords" change
```

## Run the MCP endpoint

```bash
dotnet run --project src/DepIndex.Mcp -- --db /tmp/demo.db --config samples/depindex.json
# endpoint: http://localhost:5080/mcp (--urls http://127.0.0.1:5099 changes the address)
```

Point VS Code (`.vscode/mcp.json`) or another MCP client at the URL. Tools: `search`, `usages`, `deps`,
`versions`, `impact`, `gaps`. All are read-only and return at most 50 rows (D13). No authentication (D34).

## Debugging

- See what one file gives: write a parser test with the file text inline (see `docs/learnings/testing-patterns.md`).
- See why an edge is weak: `R gaps`, then `R usages <kind> <name>` for the evidence and confidence.
- See the stored parse result: `sqlite3 /tmp/demo.db "select path, status, message from files where repo='payments-batch'"`.
- See the graph: `sqlite3 /tmp/demo.db "select from_id, kind, to_id, confidence, stale from edges limit 20"`.
- Repo did not rescan: its head commit did not change. Use `--force`.
