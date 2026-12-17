// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DesktopUseMcp;

public sealed class McpServer
{
    private static readonly HashSet<string> SupportedProtocolVersions = new(StringComparer.Ordinal)
    {
        "2025-11-25",
        "2025-06-18",
        "2025-03-26",
        "2024-11-05",
    };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };

    public JsonObject? HandleMessage(JsonObject msg)
    {
        JsonNode? idNode = msg["id"];
        bool hasId = idNode is not null;
        string method = msg["method"]?.GetValue<string>() ?? string.Empty;
        JsonObject? paramsObj = msg["params"] as JsonObject;

        switch (method)
        {
            case "initialize":
            {
                string reqVer = paramsObj?["protocolVersion"]?.GetValue<string>() ?? string.Empty;
                string ver = SupportedProtocolVersions.Contains(reqVer) ? reqVer : "2025-03-26";
                return hasId ? Ok(idNode!, new
                {
                    protocolVersion = ver,
                    capabilities = new { tools = new { } },
                    serverInfo = new { name = "desktop-use", version = "1.0.0" },
                }) : null;
            }

            case "notifications/initialized":
            case "notifications/cancelled":
                return null;

            case "ping":
                return hasId ? Ok(idNode!, new { }) : null;

            case "tools/list":
                return hasId ? Ok(idNode!, new { tools = GetToolDefinitions() }) : null;

            case "resources/list":
                return hasId ? Ok(idNode!, new { resources = Array.Empty<object>() }) : null;

            case "prompts/list":
                return hasId ? Ok(idNode!, new { prompts = Array.Empty<object>() }) : null;

            case "tools/call":
                if (!hasId) return null;
                return HandleToolCall(idNode!, paramsObj);

            default:
                return hasId ? Error(idNode!, -32601, $"Method not found: {method}") : null;
        }
    }

    private JsonObject HandleToolCall(JsonNode idNode, JsonObject? paramsObj)
    {
        string name = paramsObj?["name"]?.GetValue<string>() ?? string.Empty;
        JsonObject args = paramsObj?["arguments"] as JsonObject ?? new JsonObject();

        try
        {
            object resultPayload = name switch
            {
                "get_screen_info" => TextResult(ScreenCapture.GetScreenInfo()),
                "take_screenshot" => HandleScreenshot(args),
                "mouse_move" => HandleMouseMove(args),
                "mouse_click" => HandleMouseClick(args),
                "mouse_drag" => HandleMouseDrag(args),
                "mouse_scroll" => HandleMouseScroll(args),
                "type_text" => HandleTypeText(args),
                "key_press" => HandleKeyPress(args),
                "list_windows" => TextResult(new
                {
                    windows = WindowTools.ListWindows(GetBool(args, "includeEmptyTitle", false))
                }),
                "focus_window" => TextResult(WindowTools.FocusWindow(
                    GetLongNullable(args, "hwnd"),
                    GetString(args, "titleContains"))),
                "get_ui_elements" => TextResult(WindowTools.GetUiElements(
                    GetLongNullable(args, "hwnd"),
                    GetString(args, "titleContains"),
                    GetInt(args, "maxDepth", 4),
                    GetInt(args, "maxNodes", 120))),
                "wait_ms" => HandleWait(args),
                _ => throw new ArgumentException($"未知工具: {name}"),
            };

            return Ok(idNode, resultPayload);
        }
        catch (Exception ex)
        {
            return Ok(idNode, new
            {
                isError = true,
                content = new object[]
                {
                    new { type = "text", text = $"工具执行失败 ({name}): {ex.Message}" }
                }
            });
        }
    }

    private static object HandleScreenshot(JsonObject args)
    {
        var cap = ScreenCapture.Capture(
            displayIndex: GetIntNullable(args, "displayIndex"),
            allMonitors: GetBool(args, "allMonitors", false),
            x: GetIntNullable(args, "x"),
            y: GetIntNullable(args, "y"),
            width: GetIntNullable(args, "width"),
            height: GetIntNullable(args, "height"),
            maxWidth: GetInt(args, "maxWidth", 0),
            format: GetString(args, "format") ?? "jpeg",
            quality: GetInt(args, "quality", 88),
            includeCursor: GetBool(args, "includeCursor", true),
            savePath: GetString(args, "savePath"));

        var meta = new
        {
            originX = cap.OriginX,
            originY = cap.OriginY,
            physicalWidth = cap.PhysicalWidth,
            physicalHeight = cap.PhysicalHeight,
            imageWidth = cap.ImageWidth,
            imageHeight = cap.ImageHeight,
            scaleX = Math.Round(cap.ScaleX, 4),
            scaleY = Math.Round(cap.ScaleY, 4),
            cursorX = cap.CursorX,
            cursorY = cap.CursorY,
            savedPath = cap.SavedPath,
            note = "所有鼠标操作均使用物理屏幕像素坐标；当 maxWidth=0 时图像尺寸与物理像素 1:1 对应。",
        };

        return new
        {
            content = new object[]
            {
                new { type = "image", data = cap.Base64Data, mimeType = cap.MimeType },
                new { type = "text", text = JsonSerializer.Serialize(meta, JsonOpts) },
            }
        };
    }

    private static object HandleMouseMove(JsonObject args)
    {
        int x = RequireInt(args, "x");
        int y = RequireInt(args, "y");
        NativeInput.MoveMouse(x, y);
        return TextResult(new { movedTo = new { x, y } });
    }

    private static object HandleMouseClick(JsonObject args)
    {
        int x = RequireInt(args, "x");
        int y = RequireInt(args, "y");
        string button = GetString(args, "button") ?? "left";
        int clicks = GetInt(args, "clicks", 1);
        NativeInput.ClickMouse(x, y, button, clicks);
        return TextResult(new { clicked = new { x, y, button, clicks } });
    }

    private static object HandleMouseDrag(JsonObject args)
    {
        int startX = RequireInt(args, "startX");
        int startY = RequireInt(args, "startY");
        int endX = RequireInt(args, "endX");
        int endY = RequireInt(args, "endY");
        string button = GetString(args, "button") ?? "left";
        int steps = GetInt(args, "steps", 12);
        NativeInput.DragMouse(startX, startY, endX, endY, button, steps);
        return TextResult(new { dragged = new { startX, startY, endX, endY, button } });
    }

    private static object HandleMouseScroll(JsonObject args)
    {
        int? x = GetIntNullable(args, "x");
        int? y = GetIntNullable(args, "y");
        int deltaY = GetInt(args, "deltaY", 0);
        int deltaX = GetInt(args, "deltaX", 0);
        NativeInput.ScrollMouse(x, y, deltaY, deltaX);
        return TextResult(new { scrolled = new { x, y, deltaY, deltaX } });
    }

    private static object HandleTypeText(JsonObject args)
    {
        string text = args["text"]?.GetValue<string>() ?? throw new ArgumentException("缺少 text 参数");
        int delayMs = GetInt(args, "delayMs", 4);
        NativeInput.TypeUnicodeText(text, delayMs);
        return TextResult(new { typedLength = text.Length });
    }

    private static object HandleKeyPress(JsonObject args)
    {
        var keys = new List<string>();
        if (args["keys"] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                string? s = item?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(s)) keys.Add(s);
            }
        }
        string? single = GetString(args, "key");
        if (keys.Count == 0 && !string.IsNullOrWhiteSpace(single))
        {
            keys.AddRange(single.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        }

        NativeInput.PressHotkey(keys);
        return TextResult(new { pressed = keys });
    }

    private static object HandleWait(JsonObject args)
    {
        int ms = Math.Clamp(GetInt(args, "milliseconds", 500), 10, 30000);
        Thread.Sleep(ms);
        return TextResult(new { waitedMs = ms });
    }

    private static object TextResult(object data) => new
    {
        content = new object[]
        {
            new { type = "text", text = JsonSerializer.Serialize(data, JsonOpts) }
        }
    };

    private static JsonObject Ok(JsonNode idNode, object result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = idNode.DeepClone(),
        ["result"] = JsonSerializer.SerializeToNode(result, JsonOpts),
    };

    private static JsonObject Error(JsonNode idNode, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = idNode.DeepClone(),
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message,
        },
    };

    private static int RequireInt(JsonObject args, string key) =>
        args[key]?.GetValue<int>() ?? throw new ArgumentException($"缺少整数参数: {key}");

    private static int GetInt(JsonObject args, string key, int def)
    {
        try { return args[key] is null ? def : args[key]!.GetValue<int>(); } catch { return def; }
    }

    private static int? GetIntNullable(JsonObject args, string key)
    {
        try { return args[key] is null ? null : args[key]!.GetValue<int>(); } catch { return null; }
    }

    private static long? GetLongNullable(JsonObject args, string key)
    {
        try { return args[key] is null ? null : args[key]!.GetValue<long>(); } catch { return null; }
    }

    private static bool GetBool(JsonObject args, string key, bool def)
    {
        try { return args[key] is null ? def : args[key]!.GetValue<bool>(); } catch { return def; }
    }

    private static string? GetString(JsonObject args, string key)
    {
        try { return args[key]?.GetValue<string>(); } catch { return null; }
    }

    internal static object[] GetToolDefinitions() =>
    [
        new
        {
            name = "get_screen_info",
            description = "获取所有物理显示器的分辨率、坐标边界、虚拟桌面大小与当前鼠标指针位置（物理像素坐标系）。",
            inputSchema = new { type = "object", properties = new { } }
        },
        new
        {
            name = "take_screenshot",
            description = "截取 Windows 桌面、指定显示器或指定区域的画面并返回图像与坐标元信息。默认返回 1:1 物理像素 JPEG（可直接按返回图像坐标点击）。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    displayIndex = new { type = "integer", description = "可选显示器索引（默认主屏）。" },
                    allMonitors = new { type = "boolean", description = "为 true 时截取整个多屏虚拟桌面。" },
                    x = new { type = "integer", description = "可选区域截屏左上角 X（物理像素）。" },
                    y = new { type = "integer", description = "可选区域截屏左上角 Y（物理像素）。" },
                    width = new { type = "integer", description = "可选区域宽度。" },
                    height = new { type = "integer", description = "可选区域高度。" },
                    maxWidth = new { type = "integer", description = "可选最大宽度缩放（默认 0 表示不缩放 1:1）。" },
                    format = new { type = "string", @enum = new[] { "jpeg", "png" }, description = "图像格式（默认 jpeg）。" },
                    quality = new { type = "integer", description = "JPEG 质量 30-100（默认 88）。" },
                    includeCursor = new { type = "boolean", description = "是否在截图中标记当前鼠标指针位置（默认 true）。" },
                    savePath = new { type = "string", description = "可选：同时保存截图到本地文件路径。" }
                }
            }
        },
        new
        {
            name = "mouse_move",
            description = "将鼠标移动到指定的物理屏幕像素坐标 (x, y)。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "x", "y" },
                properties = new
                {
                    x = new { type = "integer" },
                    y = new { type = "integer" }
                }
            }
        },
        new
        {
            name = "mouse_click",
            description = "在指定物理屏幕像素坐标 (x, y) 执行鼠标点击（支持 left/right/middle 与单击/双击）。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "x", "y" },
                properties = new
                {
                    x = new { type = "integer" },
                    y = new { type = "integer" },
                    button = new { type = "string", @enum = new[] { "left", "right", "middle" } },
                    clicks = new { type = "integer", description = "点击次数 1-3（默认 1，双击填 2）。" }
                }
            }
        },
        new
        {
            name = "mouse_drag",
            description = "从 (startX, startY) 按住鼠标拖拽到 (endX, endY)。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "startX", "startY", "endX", "endY" },
                properties = new
                {
                    startX = new { type = "integer" },
                    startY = new { type = "integer" },
                    endX = new { type = "integer" },
                    endY = new { type = "integer" },
                    button = new { type = "string", @enum = new[] { "left", "right", "middle" } },
                    steps = new { type = "integer" }
                }
            }
        },
        new
        {
            name = "mouse_scroll",
            description = "在指定坐标（可选）滚动鼠标滚轮。deltaY 正值向上、负值向下；deltaX 正值向右、负值向左。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    x = new { type = "integer" },
                    y = new { type = "integer" },
                    deltaY = new { type = "integer" },
                    deltaX = new { type = "integer" }
                }
            }
        },
        new
        {
            name = "type_text",
            description = "通过 Unicode SendInput 输入文本（支持中英文与符号，不受当前输入法中英文状态影响）。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "text" },
                properties = new
                {
                    text = new { type = "string" },
                    delayMs = new { type = "integer" }
                }
            }
        },
        new
        {
            name = "key_press",
            description = "发送单个按键或组合热键（例如 key='ctrl+c' 或 keys=['alt','tab']、'enter'、'esc'、'win+r'）。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    key = new { type = "string", description = "单键或用 + 连接的组合键，如 'ctrl+s'、'enter'。" },
                    keys = new { type = "array", items = new { type = "string" }, description = "按键数组，如 ['ctrl','shift','esc']。" }
                }
            }
        },
        new
        {
            name = "list_windows",
            description = "列出当前可见的桌面顶层窗口及其 HWND、标题、进程名、物理坐标与激活状态。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    includeEmptyTitle = new { type = "boolean" }
                }
            }
        },
        new
        {
            name = "focus_window",
            description = "恢复最小化窗口并将其置前激活（可按 hwnd 或 titleContains 匹配标题/进程名）。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    hwnd = new { type = "integer" },
                    titleContains = new { type = "string" }
                }
            }
        },
        new
        {
            name = "get_ui_elements",
            description = "通过 Windows UI Automation 读取目标窗口（默认当前前台窗口）的控件树与精确中心坐标 (centerX, centerY)，辅助精准点击。",
            inputSchema = new
            {
                type = "object",
                properties = new
                {
                    hwnd = new { type = "integer" },
                    titleContains = new { type = "string" },
                    maxDepth = new { type = "integer", description = "遍历深度 1-8（默认 4）。" },
                    maxNodes = new { type = "integer", description = "最多返回控件数 10-400（默认 120）。" }
                }
            }
        },
        new
        {
            name = "wait_ms",
            description = "等待指定毫秒数（10-30000ms），用于等待界面动画或弹窗就绪。",
            inputSchema = new
            {
                type = "object",
                required = new[] { "milliseconds" },
                properties = new
                {
                    milliseconds = new { type = "integer" }
                }
            }
        }
    ];
}
