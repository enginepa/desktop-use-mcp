// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DesktopUseMcp;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Any(a => a is "--version" or "-v"))
        {
            string ver = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
            Console.WriteLine($"desktop-use-mcp {ver} (GPL-3.0-only)");
            return 0;
        }

        if (args.Any(a => a is "--help" or "-h"))
        {
            Console.WriteLine("desktop-use-mcp - Native Windows Computer Use MCP Server (Stdio JSON-RPC 2.0)");
            Console.WriteLine("Usage: DesktopUseMcp.exe [--help | --version]");
            Console.WriteLine("When invoked without arguments, communicates via MCP JSON-RPC over stdin/stdout.");
            return 0;
        }

        NativeInput.EnsureDpiAwareness();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => InputGuard.ReleaseAllHeldInputs();

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Console.InputEncoding = utf8NoBom;
        Console.OutputEncoding = utf8NoBom;

        var server = new McpServer();
        using var reader = new StreamReader(Console.OpenStandardInput(), utf8NoBom, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        using var writer = new StreamWriter(Console.OpenStandardOutput(), utf8NoBom, leaveOpen: true) { AutoFlush = true };

        try
        {
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0) continue;

                try
                {
                    if (JsonNode.Parse(trimmed) is not JsonObject msg)
                    {
                        WriteError(writer, null, -32600, "Invalid Request");
                        continue;
                    }

                    JsonObject? resp = server.HandleMessage(msg);
                    if (resp is not null)
                    {
                        writer.WriteLine(resp.ToJsonString());
                    }
                }
                catch (JsonException)
                {
                    WriteError(writer, null, -32700, "Parse error");
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[desktop-use-mcp] unhandled error: {ex.Message}");
                }
            }
        }
        finally
        {
            InputGuard.ReleaseAllHeldInputs();
        }

        return 0;
    }

    private static void WriteError(StreamWriter writer, JsonNode? idNode, int code, string message)
    {
        var err = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = idNode?.DeepClone(),
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message,
            },
        };
        writer.WriteLine(err.ToJsonString());
    }
}
