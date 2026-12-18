// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Text.Json.Nodes;
using Xunit;

namespace DesktopUseMcp.Tests;

public class V11FeaturesTests
{
    private static IconMatcher.GrayImage CreateCanvas(int width, int height, byte bg)
    {
        byte[] px = new byte[width * height];
        Array.Fill(px, bg);
        return new IconMatcher.GrayImage(width, height, px);
    }

    private static void Blit(IconMatcher.GrayImage canvas, IconMatcher.GrayImage patch, int x, int y, bool invert = false)
    {
        for (int py = 0; py < patch.Height; py++)
        {
            for (int px = 0; px < patch.Width; px++)
            {
                byte v = patch.Pixels[py * patch.Width + px];
                if (invert) v = (byte)(255 - v);
                canvas.Pixels[(y + py) * canvas.Width + (x + px)] = v;
            }
        }
    }

    [Fact]
    public void BuiltInIcons_AllRenderWithNonZeroVariance()
    {
        foreach (string name in IconMatcher.BuiltInIcons)
        {
            var tpl = IconMatcher.CreateBuiltInTemplate(name);
            Assert.Equal(24, tpl.Width);
            Assert.Equal(24, tpl.Height);
            Assert.Contains(tpl.Pixels, p => p > 200);
            Assert.Contains(tpl.Pixels, p => p < 50);
        }

        Assert.Throws<ArgumentException>(() => IconMatcher.CreateBuiltInTemplate("nonexistent_icon"));
    }

    [Fact]
    public void MatchTemplateInGray_FindsExactAndInvertedBuiltInIcon()
    {
        var tpl = IconMatcher.CreateBuiltInTemplate("close");
        var darkCanvas = CreateCanvas(120, 80, 20);
        Blit(darkCanvas, tpl, 60, 25, invert: false);

        var matches = IconMatcher.MatchTemplateInGray(
            darkCanvas, tpl, originX: 100, originY: 200, threshold: 0.85, maxResults: 3, scales: [1.0], allowInverted: true);

        Assert.Single(matches);
        Assert.Equal(160, matches[0].X);
        Assert.Equal(225, matches[0].Y);
        Assert.Equal(172, matches[0].CenterX);
        Assert.Equal(237, matches[0].CenterY);
        Assert.True(matches[0].Score >= 0.98);

        // Light-theme inverted icon (black cross on white background)
        var lightCanvas = CreateCanvas(120, 80, 240);
        Blit(lightCanvas, tpl, 40, 20, invert: true);

        var invertedHits = IconMatcher.MatchTemplateInGray(
            lightCanvas, tpl, threshold: 0.85, scales: [1.0], allowInverted: true);
        Assert.Single(invertedHits);
        Assert.Equal(40, invertedHits[0].X);
        Assert.Equal(20, invertedHits[0].Y);

        var strictNoHits = IconMatcher.MatchTemplateInGray(
            lightCanvas, tpl, threshold: 0.85, scales: [1.0], allowInverted: false);
        Assert.Empty(strictNoHits);
    }

    [Fact]
    public void MatchTemplateInGray_MultiScaleFindsScaledIconAndRejectsFlatBackground()
    {
        var tpl = IconMatcher.CreateBuiltInTemplate("win_start");
        var scaled = IconMatcher.ResizeGray(tpl, 30, 30); // 1.25x
        var canvas = CreateCanvas(120, 80, 15);
        Blit(canvas, scaled, 45, 22);

        var hits = IconMatcher.MatchTemplateInGray(
            canvas, tpl, threshold: 0.85, scales: [0.8, 1.0, 1.25], allowInverted: true);

        Assert.NotEmpty(hits);
        Assert.InRange(hits[0].CenterX, 58, 62);
        Assert.InRange(hits[0].CenterY, 35, 39);
        Assert.Equal(1.25, hits[0].Scale);

        var flat = CreateCanvas(100, 100, 128);
        Assert.Empty(IconMatcher.MatchTemplateInGray(flat, tpl, threshold: 0.5, scales: [1.0]));
    }

    [Fact]
    public void ComputeVisualDiff_DistinguishesStaticVsChangedPatches()
    {
        var a = CreateCanvas(32, 32, 100);
        var b = CreateCanvas(32, 32, 100);
        var same = IconMatcher.ComputeVisualDiff(a, b);
        Assert.False(same.Changed);
        Assert.Equal(0.0, same.ChangedRatio);
        Assert.Equal(0.0, same.MeanAbsDiff);

        var c = CreateCanvas(32, 32, 100);
        for (int i = 0; i < 64; i++) c.Pixels[i] = 220;
        var diff = IconMatcher.ComputeVisualDiff(a, c);
        Assert.True(diff.Changed);
        Assert.True(diff.ChangedRatio > 0.05);
        Assert.True(diff.MeanAbsDiff > 5.0);
    }

    [Fact]
    public void MouseClick_WithVerifyVisualChange_ReportsNoChangeAndChangeAccurately()
    {
        int calls = 0;
        var staticPatch = CreateCanvas(32, 32, 80);
        var changedPatch = CreateCanvas(32, 32, 200);

        var serverStatic = new McpServer(
            new SnapshotEngine(),
            clickMouse: (_, _, _, _) => { },
            sleepMs: _ => { },
            capturePatch: (_, _, _) => staticPatch);

        var req = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":101,"method":"tools/call","params":{"name":"mouse_click","arguments":{"x":500,"y":500,"verifyVisualChange":true,"verifyDelayMs":30}}}
            """)!.AsObject();
        var respStatic = serverStatic.HandleMessage(req)!;
        var payloadStatic = JsonNode.Parse(respStatic["result"]!["content"]![0]!["text"]!.GetValue<string>())!;
        Assert.False(payloadStatic["visualCheck"]!["changed"]!.GetValue<bool>());

        var serverChanged = new McpServer(
            new SnapshotEngine(),
            clickMouse: (_, _, _, _) => { },
            sleepMs: _ => { },
            capturePatch: (_, _, _) => (++calls == 1 ? staticPatch : changedPatch));

        var respChanged = serverChanged.HandleMessage(req)!;
        var payloadChanged = JsonNode.Parse(respChanged["result"]!["content"]![0]!["text"]!.GetValue<string>())!;
        Assert.True(payloadChanged["visualCheck"]!["changed"]!.GetValue<bool>());
    }

    [Fact]
    public void TypeText_SupportsUnicodeScancodeClipboardAndRejectsUnknownMode()
    {
        string? capturedText = null;
        string? capturedMode = null;
        int capturedSettle = -1;

        var server = new McpServer(
            new SnapshotEngine(),
            typeTextWithMode: (text, mode, _, settleMs) =>
            {
                capturedText = text;
                capturedMode = mode;
                capturedSettle = settleMs;
            });

        var reqScan = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":102,"method":"tools/call","params":{"name":"type_text","arguments":{"text":"Hypergryph","mode":"scancode"}}}
            """)!.AsObject();
        var respScan = server.HandleMessage(reqScan)!;
        Assert.Equal("Hypergryph", capturedText);
        Assert.Equal("scancode", capturedMode);
        Assert.Null(respScan["result"]!["isError"]);

        var reqClip = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":103,"method":"tools/call","params":{"name":"type_text","arguments":{"text":"鹰角启动器","mode":"clipboard","settleMs":90}}}
            """)!.AsObject();
        var respClip = server.HandleMessage(reqClip)!;
        Assert.Equal("鹰角启动器", capturedText);
        Assert.Equal("clipboard", capturedMode);
        Assert.Equal(90, capturedSettle);
        Assert.Null(respClip["result"]!["isError"]);

        var reqBad = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":104,"method":"tools/call","params":{"name":"type_text","arguments":{"text":"abc","mode":"magic"}}}
            """)!.AsObject();
        var respBad = server.HandleMessage(reqBad)!;
        Assert.True(respBad["result"]!["isError"]!.GetValue<bool>());
    }

    [Fact]
    public void NativeInput_AsciiMappingAndScanCodes_WorkDeterministically()
    {
        Assert.True(NativeInput.TryMapAsciiToKeyStroke('a', out ushort vkA, out bool shiftA));
        Assert.Equal((ushort)'A', vkA);
        Assert.False(shiftA);

        Assert.True(NativeInput.TryMapAsciiToKeyStroke('A', out ushort vkCapA, out bool shiftCapA));
        Assert.Equal((ushort)'A', vkCapA);
        Assert.True(shiftCapA);

        Assert.True(NativeInput.TryMapAsciiToKeyStroke('@', out ushort vkAt, out bool shiftAt));
        Assert.Equal((ushort)'2', vkAt);
        Assert.True(shiftAt);

        Assert.False(NativeInput.TryMapAsciiToKeyStroke('舟', out _, out _));

        Assert.True(NativeInput.VkToScanCode((ushort)'A') > 0);
        Assert.True(NativeInput.VkToScanCode(0x11) > 0); // Ctrl
        Assert.True(NativeInput.VkToScanCode(0x0D) > 0); // Enter
    }

    [Fact]
    public void FindIcon_IsReadOnlyToolAndSchemaExposesExpectedParams()
    {
        Assert.True(McpServer.IsReadOnlyTool("find_icon"));
        Assert.False(McpServer.IsMutatingTool("find_icon"));

        var server = new McpServer();
        var req = JsonNode.Parse("""{"jsonrpc":"2.0","id":105,"method":"tools/list"}""")!.AsObject();
        var tools = server.HandleMessage(req)!["result"]!["tools"]!.AsArray();
        var findIcon = tools.Single(t => t!["name"]!.GetValue<string>() == "find_icon")!;
        var props = findIcon["inputSchema"]!["properties"]!.AsObject();

        foreach (string key in new[] { "iconName", "templatePath", "displayIndex", "windowHandle", "region", "threshold", "maxResults", "scales", "allowInverted" })
        {
            Assert.Contains(key, props.Select(p => p.Key));
        }
    }

    [Fact]
    public void HandleToolCall_RejectsUnknownParametersAndUnknownRegionProperties()
    {
        var server = new McpServer();

        var badSnapshot = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":201,"method":"tools/call","params":{"name":"get_screen_snapshot","arguments":{"forceOcr":true,"includeOcr":true}}}
            """)!.AsObject();
        var badSnapshotResp = server.HandleMessage(badSnapshot)!;
        Assert.True(badSnapshotResp["result"]!["isError"]!.GetValue<bool>());
        string errText = badSnapshotResp["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("forceOcr", errText);
        Assert.Contains("includeOcr", errText);
        Assert.Contains("ocrMode", errText);

        var badRegion = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":202,"method":"tools/call","params":{"name":"get_screen_snapshot","arguments":{"region":{"x":0,"y":0,"width":100,"height":40,"extra":1}}}}
            """)!.AsObject();
        var badRegionResp = server.HandleMessage(badRegion)!;
        Assert.True(badRegionResp["result"]!["isError"]!.GetValue<bool>());
        Assert.Contains("extra", badRegionResp["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public void RawInputTools_RequireForegroundHwnd_BlocksMismatchAndAllowsMatch()
    {
        int clickCount = 0;
        int typeCount = 0;
        var server = new McpServer(
            new SnapshotEngine(),
            getForegroundWindow: () => 0x002312FA,
            clickMouse: (_, _, _, _) => clickCount++,
            typeTextWithMode: (_, _, _, _) => typeCount++);

        // Mismatched hwnd blocks click without firing native callback
        var blockedClick = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":203,"method":"tools/call","params":{"name":"mouse_click","arguments":{"x":100,"y":100,"requireForegroundHwnd":"0x03C60AFA"}}}
            """)!.AsObject();
        var blockedResp = server.HandleMessage(blockedClick)!;
        Assert.True(blockedResp["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal(SnapshotErrorCodes.FocusChanged, blockedResp["result"]!["code"]!.GetValue<string>());
        Assert.Equal(0, clickCount);

        // Matched hwnd (hex string) allows click
        var allowedClick = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":204,"method":"tools/call","params":{"name":"mouse_click","arguments":{"x":100,"y":100,"requireForegroundHwnd":"0x002312FA"}}}
            """)!.AsObject();
        var allowedResp = server.HandleMessage(allowedClick)!;
        Assert.Null(allowedResp["result"]!["isError"]);
        Assert.Equal(1, clickCount);

        // Mismatched hwnd (decimal integer) blocks type_text
        var blockedType = JsonNode.Parse("""
            {"jsonrpc":"2.0","id":205,"method":"tools/call","params":{"name":"type_text","arguments":{"text":"powershell","mode":"scancode","requireForegroundHwnd":12345}}}
            """)!.AsObject();
        var blockedTypeResp = server.HandleMessage(blockedType)!;
        Assert.True(blockedTypeResp["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal(SnapshotErrorCodes.FocusChanged, blockedTypeResp["result"]!["code"]!.GetValue<string>());
        Assert.Equal(0, typeCount);
    }

    [Fact]
    public void SnapshotAndInputSchemas_ExposeRegionAndForegroundGuard()
    {
        var server = new McpServer();
        var req = JsonNode.Parse("""{"jsonrpc":"2.0","id":206,"method":"tools/list"}""")!.AsObject();
        var tools = server.HandleMessage(req)!["result"]!["tools"]!.AsArray();

        var snapshotProps = tools.Single(t => t!["name"]!.GetValue<string>() == "get_screen_snapshot")!["inputSchema"]!["properties"]!.AsObject();
        Assert.Contains("region", snapshotProps.Select(p => p.Key));

        foreach (string toolName in new[] { "mouse_move", "mouse_click", "mouse_drag", "mouse_scroll", "type_text", "key_press" })
        {
            var props = tools.Single(t => t!["name"]!.GetValue<string>() == toolName)!["inputSchema"]!["properties"]!.AsObject();
            Assert.Contains("requireForegroundHwnd", props.Select(p => p.Key));
        }
    }

    [Fact]
    public void SnapshotEngine_UsesRequestedOcrRegionWhenProvided()
    {
        System.Drawing.Rectangle? capturedBounds = null;
        var ocr = new StubOcrProvider(bounds =>
        {
            capturedBounds = bounds;
            return new OcrRecognitionResult(OcrProvider.StatusOk, [new OcrTextItem("https://example.com", 120, 60, 180, 20)]);
        });
        var resolver = new StubWindowResolver(new TargetWindowInfo(0x1234, "Edge", 1.0, new System.Drawing.Rectangle(0, 0, 1920, 1080)));
        var uia = new StubUiaReader();
        var engine = new SnapshotEngine(uia, ocr, resolver);

        var requested = new System.Drawing.Rectangle(100, 50, 400, 40);
        string text = engine.GetSnapshot(new SnapshotOptions { OcrMode = "force", OcrRegion = requested });

        Assert.Equal(requested, capturedBounds);
        Assert.Contains("https://example.com", text);
    }

    private sealed class StubOcrProvider(Func<System.Drawing.Rectangle, OcrRecognitionResult> handler) : IOcrProvider
    {
        public OcrRecognitionResult Recognize(System.Drawing.Rectangle screenBounds) => handler(screenBounds);
    }

    private sealed class StubWindowResolver(TargetWindowInfo info) : IWindowResolver
    {
        public TargetWindowInfo Resolve(SnapshotOptions options) => info;
    }

    private sealed class StubUiaReader : IUiaTreeReader
    {
        public IUiaNode GetRoot(long hwnd) => new EmptyUiaNode();
    }

    private sealed class EmptyUiaNode : IUiaNode
    {
        public string Name => string.Empty;
        public string Role => "Window";
        public string Value => string.Empty;
        public bool IsOffscreen => false;
        public bool IsKeyboardFocusable => false;
        public double RectX => 0;
        public double RectY => 0;
        public double RectWidth => 1920;
        public double RectHeight => 1080;
        public IEnumerable<IUiaNode> GetChildren() => [];
    }
}
