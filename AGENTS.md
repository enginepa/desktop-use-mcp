# Repository Guidelines (`desktop-use-mcp`)

## Architecture & Scope
- `src/DesktopUseMcp/`: .NET 8 (`net8.0-windows`) native Windows Stdio MCP server (`PerMonitorV2` DPI aware, Win32 `SendInput`, `Graphics.CopyFromScreen`, and Windows `UIAutomation`).
- `tests/DesktopUseMcp.Tests/`: xUnit unit & MCP stdio protocol tests.
- All stdout output must strictly follow newline-delimited JSON-RPC 2.0 (UTF-8 without BOM). Diagnostic logs belong on `stderr` only.

## Build & Verification Commands
- Build: `dotnet build DesktopUseMcp.sln -c Release`
- Test: `dotnet test DesktopUseMcp.sln -c Release`

## Privacy & Release Rules
- Never commit `.local/`, `.env`, credentials, personal emails, or machine-specific absolute paths.
- Keep `docs/` (if added) strictly user-facing; keep internal plans or compliance notes inside `.local/`.
- Always run `dotnet test` and pre-push audit checks before pushing to remote.
