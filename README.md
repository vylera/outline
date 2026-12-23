# outline

`outline` prints the types and members in source files with line numbers so an AI agent can find code without reading whole files. It only reads files (plus read-only `git diff` for `--changed`): no cache, no background process, no network.

> **Note:** Built with AI agents under my direction.

## For AI agents

Use `outline` before opening source files. Start at the top and stop as soon as you have the answer.

| Question | Command |
|---|---|
| What is in this repo? | `outline . --map` |
| What is in this folder or file? | `outline <path>` |
| Where is `Name`? | `outline . --find Name` |
| What does it do, and what does it call? | `outline <file> --body Name --with-calls` |
| Who uses it? | `outline . --refs Name` |
| What has changed? | `outline . --changed [git ref]` |

Open the file itself when you are about to edit it, when you need code outside a named member (top-level statements, usings, config), or when `outline` lists too little.

Limits: TypeScript is approximate (exports only, no class members, and `--with-calls` is C# only). `--refs` matches by name, so it can include unrelated symbols. Output stops at 200 lines; narrow the path before using `--all`.

Paste this into your `AGENTS.md` or `CLAUDE.md`:

```markdown
Use `outline` to explore C# and TypeScript code before opening files: `outline . --map` (overview),
`outline <path>` (types and members), `--find NAME`, `<file> --body NAME --with-calls` (source),
`--refs NAME` (uses, matched by name), `--changed [git ref]`. Path comes first. TypeScript results
are approximate (exports only). Open the whole file when you edit it or `outline` shows too little.
```

## Use Cases

- **Low-token codebase navigation for AI agents:** Get a repo overview (`--map`), locate symbols (`--find`), or inspect exact member bodies and callee signatures (`--body --with-calls`) without loading entire files.
- **Impact & usage checks:** Find every reference to a name across a repo (`--refs`) or list only the types and members touched in a diff (`--changed`).
- **Tooling integration:** Use `--json` with any command for structured output in scripts and agent workflows.

## Build & Test

Requires .NET 11 SDK.

```powershell
dotnet build -c Release
dotnet test
```

## Usage

```text
outline <file or folder>                  One line per type: path:line, name, member(params):line
outline <path> --find NAME                Types/members whose name contains NAME (path:line)
outline <path> --refs NAME                Every place NAME is used, grouped by file (matches by name; may include other symbols with the same name)
outline <path> --map [--limit N]          Repo overview (folders, then most-used types) in at most N lines (default 80)
outline <path> --changed [git ref]        Only types/members touched since git ref (default: uncommitted changes)
outline <path> --body NAME [--with-calls] Source of matching member(s)/type (and signatures of repo methods called)
outline <path> ... --all                  Remove the default 200-line output limit
outline <path> ... --json                 Emit JSON output for any command
```

Output (except `--body` and `--map`) stops at 200 lines by default and says how many lines were omitted. Pass `--all` to show everything. If a name matches multiple members, all matches are listed rather than picking one.

## Supported Languages

- **C# (`.cs`)**: Parsed in parallel with Roslyn syntax only (`Microsoft.CodeAnalysis.CSharp`), without loading projects. Reports classes, structs, records, record structs, interfaces, enums, delegates, nested types (`Outer.Inner`), partial declarations, primary constructor parameters, and overloads with parameter names and member line numbers. `outline`/`--find` report the identifier line; `--body` includes attributes and full span. `--refs`, `--map`, and `--with-calls` reuse the in-memory syntax trees for the run and skip comments/strings.
- **TypeScript / TSX (`.ts`, `.tsx`)**: Simple line-based scan for exported `function`, `class`, `interface`, `type`, `enum`, and `const`/`let`/`var` declarations. **This part is approximate**—it does not run a TypeScript parser, so it misses non-exported items, class members, re-exports, and unusual export formatting.

## Filtering & Errors

- Respects `.gitignore` files (including parent and nested ones) using an in-memory matcher.
- Always skips `bin`, `obj`, `node_modules`, and `.git`.
- Unparseable or unreadable files are reported in a single line and never stop the run.

## Known Limitations

- C# top-level statements (without a declared type) are not listed.
- TypeScript/TSX scanning is approximate (exports only).
- `--refs` matches by identifier name (no semantic resolution), so unrelated symbols sharing the same name are included.

## Install

```powershell
dotnet publish src/Outline -c Release -r win-x64 --no-self-contained -p:PublishReadyToRun=true -o ../bin
```
