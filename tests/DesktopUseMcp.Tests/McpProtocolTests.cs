// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Xunit;

namespace DesktopUseMcp.Tests;

public class McpProtocolTests
{
    [Fact]
    public void Initialize_EchoesSupportedProtocolVersion()
    {
        var server = new McpServer();
        var req = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25"}}
            """)!.AsObject();

        var resp = server.HandleMessage(req);

        Assert.NotNull(resp);
        Assert.Equal("2025-11-25", resp!["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.Equal("desktop-use", resp["result"]!["serverInfo"]!["name"]!.GetValue<string>());
    }

    [Fact]
    public void Initialize_FallsBackWhenUnsupportedVersion()
    {
        var server = new McpServer();
        var req = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":2,"method":"initialize","params":{"protocolVersion":"1999-01-01"}}
            """)!.AsObject();

        var resp = server.HandleMessage(req);

        Assert.NotNull(resp);
        Assert.Equal("2025-03-26", resp!["result"]!["protocolVersion"]!.GetValue<string>());
    }

    [Fact]
    public void Notifications_ReturnNull()
    {
        var server = new McpServer();
        var req = JsonNode.Parse("""{"jsonrpc":"2.0","method":"notifications/initialized"}""")!.AsObject();

        Assert.Null(server.HandleMessage(req));
    }

    [Fact]
    public void ToolsList_ReturnsAll16Tools()
    {
        var server = new McpServer();
        var req = JsonNode.Parse("""{"jsonrpc":"2.0","id":3,"method":"tools/list"}""")!.AsObject();

        var resp = server.HandleMessage(req)!;
        var tools = resp["result"]!["tools"]!.AsArray();

        Assert.Equal(16, tools.Count);
        var names = tools.Select(t => t!["name"]!.GetValue<string>()).ToHashSet();
        foreach (string expected in new[]
                 {
                     "get_screen_info", "get_screen_snapshot", "take_screenshot", "find_icon",
                     "mouse_move", "mouse_click", "mouse_drag", "mouse_scroll",
                     "type_text", "key_press", "click_element", "type_into_element",
                     "list_windows", "focus_window", "get_ui_elements", "wait_ms",
                 })
        {
            Assert.Contains(expected, names);
        }

        Assert.Equal(16, names.Count);
    }

    [Fact]
    public void TakeScreenshotSchema_IncludesTier3RegionAndCompressionParameters()
    {
        var server = new McpServer();
        var req = JsonNode.Parse("""{"jsonrpc":"2.0","id":31,"method":"tools/list"}""")!.AsObject();
        var tools = server.HandleMessage(req)!["result"]!["tools"]!.AsArray();
        var takeScreenshot = tools.Single(t => t!["name"]!.GetValue<string>() == "take_screenshot")!;
        var props = takeScreenshot["inputSchema"]!["properties"]!.AsObject();

        Assert.Equal(1280, props["maxWidth"]!["default"]!.GetValue<int>());
        Assert.Equal("jpeg", props["format"]!["default"]!.GetValue<string>());
        Assert.Equal(75, props["quality"]!["default"]!.GetValue<int>());
        Assert.Contains("windowHandle", props.Select(p => p.Key));
        Assert.NotNull(props["region"]);
        Assert.Equal("object", props["region"]!["type"]!.GetValue<string>());
        var regionProps = props["region"]!["properties"]!.AsObject();
        Assert.Contains("x", regionProps.Select(p => p.Key));
        Assert.Contains("y", regionProps.Select(p => p.Key));
        Assert.Contains("width", regionProps.Select(p => p.Key));
        Assert.Contains("height", regionProps.Select(p => p.Key));
    }

    [Fact]
    public void TextFirstToolSchemas_ExposeSnapshotAndElementParameters()
    {
        var server = new McpServer();
        var req = JsonNode.Parse("""{"jsonrpc":"2.0","id":32,"method":"tools/list"}""")!.AsObject();
        var tools = server.HandleMessage(req)!["result"]!["tools"]!.AsArray();

        var snapshot = tools.Single(t => t!["name"]!.GetValue<string>() == "get_screen_snapshot")!;
        var snapshotProps = snapshot["inputSchema"]!["properties"]!.AsObject();
        foreach (string key in new[]
                 {
                     "windowHandle", "windowTitle", "maxElements", "maxDepth",
                     "timeoutMs", "ocrMode", "minUiaNodes", "diffFromLast",
                 })
        {
            Assert.Contains(key, snapshotProps.Select(p => p.Key));
        }

        var click = tools.Single(t => t!["name"]!.GetValue<string>() == "click_element")!;
        var clickProps = click["inputSchema"]!["properties"]!.AsObject();
        Assert.Contains(click["inputSchema"]!["required"]!.AsArray(), n => n!.GetValue<string>() == "elementId");
        Assert.Contains("snapshotId", clickProps.Select(p => p.Key));
        Assert.Contains("button", clickProps.Select(p => p.Key));
        Assert.Contains("doubleClick", clickProps.Select(p => p.Key));
        Assert.Contains("autoRefocus", clickProps.Select(p => p.Key));

        var typeInto = tools.Single(t => t!["name"]!.GetValue<string>() == "type_into_element")!;
        var typeIntoProps = typeInto["inputSchema"]!["properties"]!.AsObject();
        var required = typeInto["inputSchema"]!["required"]!.AsArray();
        Assert.Contains(required, n => n!.GetValue<string>() == "elementId");
        Assert.Contains(required, n => n!.GetValue<string>() == "text");
        Assert.Contains("clearFirst", typeIntoProps.Select(p => p.Key));
        Assert.Contains("submit", typeIntoProps.Select(p => p.Key));
        Assert.Contains("autoRefocus", typeIntoProps.Select(p => p.Key));
    }

    [Fact]
    public void UnknownMethod_ReturnsMethodNotFoundError()
    {
        var server = new McpServer();
        var req = JsonNode.Parse("""{"jsonrpc":"2.0","id":4,"method":"unknown/foo"}""")!.AsObject();

        var resp = server.HandleMessage(req)!;
        Assert.Equal(-32601, resp["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public void UnknownTool_ReturnsIsErrorResult()
    {
        var server = new McpServer();
        var req = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"no_such_tool","arguments":{}}}
            """)!.AsObject();

        var resp = server.HandleMessage(req)!;
        Assert.True(resp["result"]!["isError"]!.GetValue<bool>());
    }

    [Fact]
    public void MissingRequiredParams_ReturnsIsErrorResult()
    {
        var server = new McpServer();
        var req = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"mouse_click","arguments":{"x":100}}}
            """)!.AsObject();

        var resp = server.HandleMessage(req)!;
        Assert.True(resp["result"]!["isError"]!.GetValue<bool>());
    }

    [Fact]
    public void ToAbsoluteVirtualCoord_MapsPrimaryAndNegativeMultiMonitor()
    {
        Assert.Equal((0, 0), NativeInput.ToAbsoluteVirtualCoord(0, 0, 0, 0, 2560, 1440));
        Assert.Equal((65535, 65535), NativeInput.ToAbsoluteVirtualCoord(2559, 1439, 0, 0, 2560, 1440));

        // Left secondary monitor starting at -1920
        Assert.Equal((0, 0), NativeInput.ToAbsoluteVirtualCoord(-1920, 0, -1920, 0, 4480, 1440));
        // Clamping out-of-bounds
        Assert.Equal((65535, 65535), NativeInput.ToAbsoluteVirtualCoord(99999, 99999, 0, 0, 2560, 1440));
    }

    [Fact]
    public void MapKey_HandlesModifiersFunctionsAndInvalid()
    {
        Assert.Equal(((ushort)0x11, false), NativeInput.MapKey("ctrl"));
        Assert.Equal(((ushort)0x5B, true), NativeInput.MapKey("win"));
        Assert.Equal(((ushort)0x74, false), NativeInput.MapKey("f5"));
        Assert.Equal(((ushort)'A', false), NativeInput.MapKey("a"));
        Assert.Throws<ArgumentException>(() => NativeInput.MapKey("not_a_real_key"));
    }

    [Fact]
    public void Executable_StdioHandshakeAndScreenInfo_WorksEndToEnd()
    {
        string exePath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "src", "DesktopUseMcp", "bin", "Release", "net8.0-windows10.0.19041.0", "DesktopUseMcp.exe"));

        if (!File.Exists(exePath))
        {
            exePath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "src", "DesktopUseMcp", "bin", "Release", "net8.0-windows", "DesktopUseMcp.exe"));
        }

        if (!File.Exists(exePath))
        {
            exePath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "src", "DesktopUseMcp", "bin", "Debug", "net8.0-windows10.0.19041.0", "DesktopUseMcp.exe"));
        }

        if (!File.Exists(exePath))
        {
            exePath = Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "..",
                "src", "DesktopUseMcp", "bin", "Debug", "net8.0-windows", "DesktopUseMcp.exe"));
        }

        Assert.True(File.Exists(exePath), $"Executable not found: {exePath}");

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = new UTF8Encoding(false),
        };

        using var proc = Process.Start(psi)!;
        proc.StandardInput.WriteLine("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25"}}""");
        proc.StandardInput.WriteLine("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        proc.StandardInput.WriteLine("""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"get_screen_info","arguments":{}}}""");
        proc.StandardInput.WriteLine("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"wait_ms","arguments":{"milliseconds":20}}}""");
        proc.StandardInput.Close();

        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        Assert.True(proc.WaitForExit(10000));
        Assert.Equal(0, proc.ExitCode);
        Assert.Equal(string.Empty, stderr);

        var lines = stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(3, lines.Length);

        var screenResp = JsonNode.Parse(lines[1])!;
        string screenText = screenResp["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("virtualScreen", screenText);
    }
}
