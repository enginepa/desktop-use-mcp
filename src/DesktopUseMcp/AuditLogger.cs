// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DesktopUseMcp;

public sealed record AuditEntry(
    string Ts,
    string Tool,
    string? Tier,
    string? OcrStatus,
    string? OcrTrigger,
    string? CaptureMode,
    int? Uia,
    int? Ocr,
    long ElapsedMs,
    bool Ok,
    string? ErrorCode);

/// <summary>
/// Optional thread-safe UTF-8 JSONL audit logger activated via DESKTOP_USE_AUDIT_LOG
/// (or an explicit path in tests). Failures never break tool execution.
/// </summary>
public sealed class AuditLogger
{
    public const string EnvVarName = "DESKTOP_USE_AUDIT_LOG";

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly object _gate = new();
    private readonly Func<string?> _pathResolver;

    public AuditLogger(string? explicitPath = null)
    {
        if (explicitPath is not null)
        {
            string trimmed = explicitPath.Trim();
            _pathResolver = () => trimmed.Length > 0 ? trimmed : null;
        }
        else
        {
            _pathResolver = () =>
            {
                string? env = Environment.GetEnvironmentVariable(EnvVarName);
                return string.IsNullOrWhiteSpace(env) ? null : env.Trim();
            };
        }
    }

    public void Write(AuditEntry entry)
    {
        string? path = _pathResolver();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string line = JsonSerializer.Serialize(entry, JsonOpts) + "\n";
            lock (_gate)
            {
                File.AppendAllText(path, line, Utf8NoBom);
            }
        }
        catch
        {
            // Never let audit I/O failures disrupt MCP tool responses.
        }
    }
}
