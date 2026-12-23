# outline

`outline` prints the types and members in source files with line numbers so an AI agent can locate code without reading whole files. It only reads files: no cache, no background process, no network.

## Build & Test

Requires .NET 11 SDK.

```powershell
dotnet build -c Release
dotnet test
```

## Usage

```text
outline <file or folder>             One line per type: path:line, name, member names with parameter names
outline <path> --find NAME           Types and members whose name contains NAME (case-insensitive), as path:line
outline <path> --body NAME           Print only the source of the matching member (or type)
outline <path> --all                 Remove the default 200-line output limit
```

Output (except `--body`) stops at 200 lines by default and prints how many lines were omitted. Pass `--all` to show everything.

## Supported Languages

- **C# (`.cs`)**: Parsed with Roslyn syntax only (`Microsoft.CodeAnalysis.CSharp`), without loading projects or resolving types. Reports classes, structs, records, record structs, interfaces, enums, delegates, nested types (`Outer.Inner`), partial declarations, and overloads with parameter names. Primary constructor parameters are shown on the type name. `outline` and `--find` report the declaration identifier line (`--find` paths start at the current folder); `--body` includes attributes and the full declaration span.
- **TypeScript / TSX (`.ts`, `.tsx`)**: Simple line-based scan for exported `function`, `class`, `interface`, `type`, `enum`, and `const`/`let`/`var` declarations. **This part is approximate**—it does not run a TypeScript parser, so it misses non-exported items, class members, re-exports, and unusual export formatting, and `--body` finds the end by bracket depth and indentation.

## Filtering & Errors

- Respects `.gitignore` files (including nested ones) using an in-memory matcher.
- Always skips `bin`, `obj`, `node_modules`, and `.git`.
- Unparseable or unreadable files are reported in a single line and never stop the run.

## Known Limitations

- C# top-level statements (without a declared type) are not listed.
- TypeScript/TSX scanning is approximate (exports only).
- `--body` prints every matching overload or duplicate name separated by a blank line; if no member matches, it falls back to matching a type name.

## Install

```powershell
dotnet publish src/Outline -c Release -r win-x64 --no-self-contained -p:PublishReadyToRun=true -o ../bin
```
