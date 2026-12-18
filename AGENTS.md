# Repository Guidelines (`desktop-use-mcp`)

## Architecture & Scope
- `src/DesktopUseMcp/`: .NET 8 (`net8.0-windows10.0.19041.0`) native Windows Stdio MCP server (`PerMonitorV2` DPI aware, Win32 `SendInput`, `Graphics.CopyFromScreen`, Windows `UIAutomation`, and WinRT OCR).
- Text-First three-tier modules: `SnapshotEngine.cs` (UIA traversal, compact text snapshot, diff, snapshot session cache), `OcrProvider.cs` (WinRT OCR fusion/deduplication), `IconMatcher.cs` (zero-dependency multi-scale grayscale NCC template matching & click visual-diff verification), `InputGuard.cs` (serialized mutating input gate and held-key release), `NativeInput.cs` (SendInput mouse, Unicode/scancode/clipboard text input, hotkeys), `ScreenCapture.cs` (region/window crop, maxWidth scaling, JPEG/PNG encoding), and `McpServer.cs` (16 MCP tools and read-only vs mutating dispatch).
- `tests/DesktopUseMcp.Tests/`: xUnit unit, Tier 1/2/3 behavior, concurrency, and MCP stdio protocol tests.
- All stdout output must strictly follow newline-delimited JSON-RPC 2.0 (UTF-8 without BOM). Diagnostic logs belong on `stderr` only.
- Every `.cs` source file under `src/` and `tests/` must keep the `// SPDX-License-Identifier: GPL-3.0-only` header.

## Build & Verification Commands
- Build: `dotnet build DesktopUseMcp.sln -c Release`
- Test: `dotnet test DesktopUseMcp.sln -c Release`

## Privacy & Release Rules
- Never commit `.local/`, `.env`, credentials, personal emails, or machine-specific absolute paths.
- Keep `docs/` (if added) strictly user-facing; keep internal plans or compliance notes inside `.local/`.
- Always run `dotnet test` and pre-push audit checks before pushing to remote.
