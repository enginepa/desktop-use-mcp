// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using DesktopUseMcp;
using Xunit;

namespace DesktopUseMcp.Tests;

public class Tier2And3Tests
{
    private sealed class FakeUiaNode : IUiaNode
    {
        public string Name { get; init; } = string.Empty;
        public string Role { get; init; } = "Button";
        public string Value { get; init; } = string.Empty;
        public bool IsOffscreen { get; init; }
        public bool IsKeyboardFocusable { get; init; } = true;
        public double RectX { get; init; }
        public double RectY { get; init; }
        public double RectWidth { get; init; } = 40;
        public double RectHeight { get; init; } = 30;
        public List<FakeUiaNode> Children { get; } = new();

        public IEnumerable<IUiaNode> GetChildren() => Children;
    }

    private sealed class FakeUiaTreeReader : IUiaTreeReader
    {
        private readonly IUiaNode _root;

        public FakeUiaTreeReader(IUiaNode root) => _root = root;

        public IUiaNode GetRoot(long hwnd) => _root;
    }

    private sealed class FakeOcrProvider : IOcrProvider
    {
        public OcrRecognitionResult Recognize(Rectangle screenBounds) =>
            new(OcrProvider.StatusOff, Array.Empty<OcrTextItem>());
    }

    private sealed class FakeWindowResolver : IWindowResolver
    {
        private readonly TargetWindowInfo _target;

        public FakeWindowResolver(long hwnd) =>
            _target = new TargetWindowInfo(hwnd, "Tier2 Test", 1.0, new Rectangle(0, 0, 800, 600));

        public TargetWindowInfo Resolve(SnapshotOptions options) => _target;
    }

    private sealed class InputSpy
    {
        public int ClickCount { get; private set; }
        public int TypeCount { get; private set; }
        public int HotkeyCount { get; private set; }

        public void Click(int x, int y, string button, int clicks) => ClickCount++;
        public void Type(string text, int delayMs) => TypeCount++;
        public void Hotkey(IReadOnlyList<string> keys) => HotkeyCount++;
    }

    private static JsonObject CallTool(McpServer server, string name, object arguments)
    {
        var req = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "tools/call",
            ["params"] = new JsonObject
            {
                ["name"] = name,
                ["arguments"] = JsonSerializer.SerializeToNode(arguments),
            },
        };

        return server.HandleMessage(req)!;
    }

    private static McpServer CreateSnapshotServer(long hwnd, InputSpy spy)
    {
        var root = new FakeUiaNode
        {
            Role = "Window",
            Name = "Main",
            RectX = 0,
            RectY = 0,
            RectWidth = 400,
            RectHeight = 300,
            IsKeyboardFocusable = false,
        };
        root.Children.Add(new FakeUiaNode
        {
            Role = "Button",
            Name = "Ok",
            RectX = 10,
            RectY = 20,
            RectWidth = 80,
            RectHeight = 30,
        });

        var engine = new SnapshotEngine(
            new FakeUiaTreeReader(root),
            new FakeOcrProvider(),
            new FakeWindowResolver(hwnd));
        engine.GetSnapshot(new SnapshotOptions { OcrMode = "off" });

        return new McpServer(
            engine,
            getForegroundWindow: () => hwnd,
            clickMouse: spy.Click,
            typeText: spy.Type,
            pressHotkey: spy.Hotkey,
            focusWindow: _ => new { },
            sleepMs: _ => { },
            elevationProbe: _ => new WindowTools.WindowElevationInfo(string.Empty, false),
            currentElevationProbe: () => false);
    }

    private static void AssertStructuredError(JsonObject response, string expectedCode)
    {
        JsonNode result = response["result"]!;
        Assert.True(result["isError"]!.GetValue<bool>());
        Assert.Equal(expectedCode, result["code"]!.GetValue<string>());
        Assert.Equal(expectedCode, result["structuredContent"]!["code"]!.GetValue<string>());

        string text = result["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains(expectedCode, text);
        Assert.Contains("get_screen_snapshot", text);
    }

    [Fact]
    public void TakeScreenshot_RejectsInvalidRegionArguments()
    {
        var server = new McpServer();

        JsonObject nonPositive = CallTool(server, "take_screenshot", new
        {
            region = new { x = 0, y = 0, width = 0, height = 16 },
        });
        Assert.True(nonPositive["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("region.width", nonPositive["result"]!["content"]![0]!["text"]!.GetValue<string>());

        JsonObject negative = CallTool(server, "take_screenshot", new
        {
            region = new { x = 0, y = 0, width = 16, height = -1 },
        });
        Assert.True(negative["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("region.height", negative["result"]!["content"]![0]!["text"]!.GetValue<string>());

        JsonObject wrongType = CallTool(server, "take_screenshot", new { region = "0,0,10,10" });
        Assert.True(wrongType["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("region", wrongType["result"]!["content"]![0]!["text"]!.GetValue<string>());

        JsonObject missingField = CallTool(server, "take_screenshot", new
        {
            region = new { x = 0, y = 0, width = 16 },
        });
        Assert.True(missingField["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("height", missingField["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public void ScreenCapture_ResolveBounds_UsesRegionAndValidatesDimensions()
    {
        Rectangle rect = ScreenCapture.ResolveBounds(region: new ScreenCapture.CaptureRegion(12, 34, 56, 78));
        Assert.Equal(new Rectangle(12, 34, 56, 78), rect);

        Assert.Throws<ArgumentException>(() =>
            ScreenCapture.ResolveBounds(region: new ScreenCapture.CaptureRegion(0, 0, 0, 10)));
        Assert.Throws<ArgumentException>(() =>
            ScreenCapture.ResolveBounds(region: new ScreenCapture.CaptureRegion(0, 0, 10, 0)));
    }

    [Fact]
    public void TakeScreenshot_Capture_SupportsRegionFormatAndMaxWidth()
    {
        var pngServer = new McpServer();
        JsonObject pngResp = CallTool(pngServer, "take_screenshot", new
        {
            region = new { x = 0, y = 0, width = 8, height = 8 },
            format = "png",
            maxWidth = 0,
            includeCursor = false,
        });
        JsonNode pngResult = pngResp["result"]!;
        Assert.False(pngResult["isError"]?.GetValue<bool>() ?? false);
        Assert.Equal("image/png", pngResult["content"]![0]!["mimeType"]!.GetValue<string>());
        JsonNode pngMeta = JsonNode.Parse(pngResult["content"]![1]!["text"]!.GetValue<string>())!;
        Assert.Equal(8, pngMeta["physicalWidth"]!.GetValue<int>());
        Assert.Equal(8, pngMeta["physicalHeight"]!.GetValue<int>());
        Assert.Equal(8, pngMeta["imageWidth"]!.GetValue<int>());
        Assert.Equal(8, pngMeta["imageHeight"]!.GetValue<int>());

        var jpegServer = new McpServer();
        JsonObject jpegResp = CallTool(jpegServer, "take_screenshot", new
        {
            region = new { x = 0, y = 0, width = 16, height = 8 },
            format = "jpeg",
            quality = 60,
            maxWidth = 4,
            includeCursor = false,
        });
        JsonNode jpegResult = jpegResp["result"]!;
        Assert.False(jpegResult["isError"]?.GetValue<bool>() ?? false);
        Assert.Equal("image/jpeg", jpegResult["content"]![0]!["mimeType"]!.GetValue<string>());
        JsonNode jpegMeta = JsonNode.Parse(jpegResult["content"]![1]!["text"]!.GetValue<string>())!;
        Assert.Equal(16, jpegMeta["physicalWidth"]!.GetValue<int>());
        Assert.Equal(8, jpegMeta["physicalHeight"]!.GetValue<int>());
        Assert.Equal(4, jpegMeta["imageWidth"]!.GetValue<int>());
        Assert.Equal(2, jpegMeta["imageHeight"]!.GetValue<int>());
        Assert.Equal(4.0, jpegMeta["scaleX"]!.GetValue<double>());
        Assert.Equal(4.0, jpegMeta["scaleY"]!.GetValue<double>());
    }

    [Fact]
    public void TakeScreenshotSchema_ExposesFormatEnumAndCompressionDefaults()
    {
        var server = new McpServer();
        var req = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 2,
            ["method"] = "tools/list",
        };

        var tools = server.HandleMessage(req)!["result"]!["tools"]!.AsArray();
        var takeScreenshot = tools.Single(t => t!["name"]!.GetValue<string>() == "take_screenshot")!;
        JsonObject props = takeScreenshot["inputSchema"]!["properties"]!.AsObject();
        string[] formats = props["format"]!["enum"]!.AsArray()
            .Select(n => n!.GetValue<string>())
            .ToArray();

        Assert.Equal(new[] { "jpeg", "png" }, formats);
        Assert.Equal(1280, props["maxWidth"]!["default"]!.GetValue<int>());
        Assert.Equal(75, props["quality"]!["default"]!.GetValue<int>());
    }

    [Fact]
    public void ClickAndTypeElement_ReturnStaleSnapshotWhenNoSessionExists()
    {
        var spy = new InputSpy();
        var engine = new SnapshotEngine(
            new FakeUiaTreeReader(new FakeUiaNode { Role = "Window", Name = "Main", RectWidth = 200, RectHeight = 200 }),
            new FakeOcrProvider(),
            new FakeWindowResolver(0x001A0B2C));
        var server = new McpServer(
            engine,
            clickMouse: spy.Click,
            typeText: spy.Type,
            pressHotkey: spy.Hotkey,
            focusWindow: _ => new { },
            sleepMs: _ => { },
            elevationProbe: _ => new WindowTools.WindowElevationInfo(string.Empty, false),
            currentElevationProbe: () => false);

        JsonObject clickResp = CallTool(server, "click_element", new { elementId = "1" });
        AssertStructuredError(clickResp, SnapshotErrorCodes.StaleSnapshot);

        JsonObject typeResp = CallTool(server, "type_into_element", new { elementId = "1", text = "hello" });
        AssertStructuredError(typeResp, SnapshotErrorCodes.StaleSnapshot);

        Assert.Equal(0, spy.ClickCount);
        Assert.Equal(0, spy.TypeCount);
        Assert.Equal(0, spy.HotkeyCount);
    }

    [Fact]
    public void ClickAndTypeElement_ReturnStaleSnapshotWhenSnapshotIdMismatches()
    {
        var spy = new InputSpy();
        McpServer server = CreateSnapshotServer(0x001A0B2C, spy);

        JsonObject clickResp = CallTool(server, "click_element", new
        {
            elementId = "2",
            snapshotId = "snap_9999",
        });
        AssertStructuredError(clickResp, SnapshotErrorCodes.StaleSnapshot);

        JsonObject typeResp = CallTool(server, "type_into_element", new
        {
            elementId = "2",
            snapshotId = "snap_9999",
            text = "hello",
        });
        AssertStructuredError(typeResp, SnapshotErrorCodes.StaleSnapshot);

        Assert.Equal(0, spy.ClickCount);
        Assert.Equal(0, spy.TypeCount);
        Assert.Equal(0, spy.HotkeyCount);
    }

    [Fact]
    public void ClickAndTypeElement_ReturnElementNotFoundForUnknownId()
    {
        var spy = new InputSpy();
        McpServer server = CreateSnapshotServer(0x001A0B2C, spy);

        JsonObject clickResp = CallTool(server, "click_element", new
        {
            elementId = "999",
            snapshotId = "snap_0001",
        });
        AssertStructuredError(clickResp, SnapshotErrorCodes.ElementNotFound);

        JsonObject typeResp = CallTool(server, "type_into_element", new
        {
            elementId = "O999",
            snapshotId = "snap_0001",
            text = "hello",
            clearFirst = true,
            submit = true,
        });
        AssertStructuredError(typeResp, SnapshotErrorCodes.ElementNotFound);

        Assert.Equal(0, spy.ClickCount);
        Assert.Equal(0, spy.TypeCount);
        Assert.Equal(0, spy.HotkeyCount);
    }
}
