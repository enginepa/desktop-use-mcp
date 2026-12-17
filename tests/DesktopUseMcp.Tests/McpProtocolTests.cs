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
    public void ToolsList_ReturnsAll12Tools()
    {
        var server = new McpServer();
        var req = JsonNode.Parse("""{"jsonrpc":"2.0","id":3,"method":"tools/list"}""")!.AsObject();

        var resp = server.HandleMessage(req)!;
        var tools = resp["result"]!["tools"]!.AsArray();

        Assert.Equal(12, tools.Count);
        var names = tools.Select(t => t!["name"]!.GetValue<string>()).ToHashSet();
        Assert.Contains("take_screenshot", names);
        Assert.Contains("mouse_click", names);
        Assert.Contains("get_ui_elements", names);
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
            "src", "DesktopUseMcp", "bin", "Release", "net8.0-windows", "DesktopUseMcp.exe"));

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
