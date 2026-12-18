// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Drawing;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace DesktopUseMcp.Tests;

public class V12FallbackTests
{
    private sealed class FakeUiaNode : IUiaNode
    {
        public string Name { get; init; } = string.Empty;
        public string Role { get; init; } = "Button";
        public string Value { get; init; } = string.Empty;
        public bool IsOffscreen { get; init; }
        public bool IsKeyboardFocusable { get; init; }
        public double RectX { get; init; }
        public double RectY { get; init; }
        public double RectWidth { get; init; }
        public double RectHeight { get; init; }
        public List<FakeUiaNode> Children { get; } = new();
        public IEnumerable<IUiaNode> GetChildren() => Children;
    }

    private sealed class FakeUiaTreeReader(FakeUiaNode root) : IUiaTreeReader
    {
        public IUiaNode GetRoot(long hwnd) => root;
    }

    private sealed class FakeOcrProvider : IOcrProvider
    {
        public OcrRecognitionResult Result { get; set; } =
            new(OcrProvider.StatusOk, new[] { new OcrTextItem("远端按钮", 420, 320, 90, 28) });
        public int CallCount { get; private set; }
        public Rectangle? LastBounds { get; private set; }

        public OcrRecognitionResult Recognize(Rectangle screenBounds)
        {
            CallCount++;
            LastBounds = screenBounds;
            return Result;
        }
    }

    private sealed class FakeWindowResolver(TargetWindowInfo target) : IWindowResolver
    {
        public TargetWindowInfo Resolve(SnapshotOptions options) => target;
    }

    [Fact]
    public void GetSnapshot_TriggersVoidFallback_WhenChromeHasManyNodesButInteriorIsEmpty()
    {
        var root = new FakeUiaNode { Role = "Window", Name = "GameViewer", RectX = 0, RectY = 0, RectWidth = 1280, RectHeight = 800 };
        for (int i = 0; i < 12; i++)
        {
            root.Children.Add(new FakeUiaNode
            {
                Role = "Button",
                Name = $"Toolbar_{i}",
                RectX = 10 + i * 80,
                RectY = 12,
                RectWidth = 60,
                RectHeight = 28,
                IsKeyboardFocusable = true,
            });
        }

        var ocr = new FakeOcrProvider();
        var engine = new SnapshotEngine(
            new FakeUiaTreeReader(root),
            ocr,
            new FakeWindowResolver(new TargetWindowInfo(0x1001, "GameViewer", 1.25, new Rectangle(0, 0, 1280, 800))));

        string output = engine.GetSnapshot(new SnapshotOptions { OcrMode = "auto", MinUiaNodes = 8 });

        Assert.Equal(1, ocr.CallCount);
        Assert.Contains("tier=L2_UIA_OCR", output);
        Assert.Contains("ocrTrigger=void_fallback", output);
        Assert.Contains("[O1] OcrText \"远端按钮\"", output);
    }

    [Fact]
    public void GetSnapshot_StaysInL1Uia_WhenInteriorHasSufficientTextNodes()
    {
        var root = new FakeUiaNode { Role = "Window", Name = "NativeApp", RectX = 0, RectY = 0, RectWidth = 1280, RectHeight = 800 };
        for (int i = 0; i < 10; i++)
        {
            root.Children.Add(new FakeUiaNode
            {
                Role = "Button",
                Name = $"Item_{i}",
                RectX = 100,
                RectY = 120 + i * 50,
                RectWidth = 140,
                RectHeight = 32,
                IsKeyboardFocusable = true,
            });
        }

        var ocr = new FakeOcrProvider();
        var engine = new SnapshotEngine(
            new FakeUiaTreeReader(root),
            ocr,
            new FakeWindowResolver(new TargetWindowInfo(0x1002, "NativeApp", 1.25, new Rectangle(0, 0, 1280, 800))));

        string output = engine.GetSnapshot(new SnapshotOptions { OcrMode = "auto", MinUiaNodes = 8 });

        Assert.Equal(0, ocr.CallCount);
        Assert.Contains("tier=L1_UIA", output);
        Assert.Contains("ocrTrigger=skipped", output);
        Assert.Contains("ocrStatus=skipped", output);
    }

    [Fact]
    public void GetSnapshot_ExplicitRegionInAutoMode_RunsOcrOnRegion()
    {
        var root = new FakeUiaNode { Role = "Window", Name = "Browser", RectX = 0, RectY = 0, RectWidth = 1280, RectHeight = 800 };
        for (int i = 0; i < 10; i++)
        {
            root.Children.Add(new FakeUiaNode
            {
                Role = "Button",
                Name = $"Btn_{i}",
                RectX = 100,
                RectY = 120 + i * 50,
                RectWidth = 120,
                RectHeight = 30,
                IsKeyboardFocusable = true,
            });
        }

        var ocr = new FakeOcrProvider();
        var engine = new SnapshotEngine(
            new FakeUiaTreeReader(root),
            ocr,
            new FakeWindowResolver(new TargetWindowInfo(0x1003, "Browser", 1.0, new Rectangle(0, 0, 1280, 800))));

        var roi = new Rectangle(200, 40, 600, 48);
        string output = engine.GetSnapshot(new SnapshotOptions { OcrMode = "auto", OcrRegion = roi });

        Assert.Equal(1, ocr.CallCount);
        Assert.Equal(roi, ocr.LastBounds);
        Assert.Contains("ocrTrigger=region", output);
        Assert.Contains("tier=L2_UIA_OCR", output);
    }

    [Theory]
    [InlineData(600, 120, 3.0)]
    [InlineData(800, 400, 2.0)]
    [InlineData(1280, 720, 2.0)]
    [InlineData(2560, 1440, 1.0)]
    [InlineData(1920, 1080, 1.0)]
    public void OcrProvider_ComputeUpscaleFactor_ScalesSmallRegionsOnly(int w, int h, double expected)
    {
        Assert.Equal(expected, OcrProvider.ComputeUpscaleFactor(w, h));
    }

    [Fact]
    public void OcrProvider_DarkBitmapLuminanceAndInvert_FlipsDarkToLight()
    {
        using var dark = new Bitmap(64, 32);
        using (var g = Graphics.FromImage(dark))
        {
            g.Clear(Color.FromArgb(20, 24, 30));
        }

        double darkLum = OcrProvider.ComputeAverageLuminance(dark);
        Assert.True(darkLum < 40.0);

        using Bitmap inverted = OcrProvider.InvertBitmap(dark);
        double lightLum = OcrProvider.ComputeAverageLuminance(inverted);
        Assert.True(lightLum > 215.0);
    }

    [Fact]
    public void OcrProvider_MergeDualLanguageItems_PrefersEnglishForAsciiWhileKeepingCjk()
    {
        var primary = new[]
        {
            new OcrTextItem("鹰角启动器", 10, 10, 120, 24),
            new OcrTextItem("192 168 100 1", 10, 50, 140, 20),
        };
        var english = new[]
        {
            new OcrTextItem("junk", 10, 10, 110, 24),
            new OcrTextItem("192.168.100.1", 10, 50, 140, 20),
            new OcrTextItem("ERR_EMPTY_RESPONSE", 10, 80, 180, 20),
        };

        IReadOnlyList<OcrTextItem> merged = OcrProvider.MergeDualLanguageItems(primary, english);

        Assert.Contains(merged, i => i.Text == "鹰角启动器");
        Assert.Contains(merged, i => i.Text == "192.168.100.1");
        Assert.Contains(merged, i => i.Text == "ERR_EMPTY_RESPONSE");
        Assert.DoesNotContain(merged, i => i.Text == "192 168 100 1");
        Assert.DoesNotContain(merged, i => i.Text == "junk");
    }

    [Fact]
    public void ScreenCapture_ClampToBounds_ClampsEdgePaddingInsideVirtualScreen()
    {
        var vs = new Rectangle(0, 0, 2560, 1440);
        Rectangle topLeft = ScreenCapture.ClampToBounds(new Rectangle(-80, -80, 200, 190), vs);
        Assert.Equal(new Rectangle(0, 0, 120, 110), topLeft);

        Rectangle bottomRight = ScreenCapture.ClampToBounds(new Rectangle(2480, 1380, 200, 160), vs);
        Assert.Equal(new Rectangle(2480, 1380, 80, 60), bottomRight);
    }

    [Fact]
    public void AuditLogger_RecordsSnapshotTierAndTimingToJsonl()
    {
        string tempLog = Path.Combine(Path.GetTempPath(), $"dum_audit_test_{Guid.NewGuid():N}.jsonl");
        try
        {
            var root = new FakeUiaNode { Role = "Window", Name = "Canvas", RectX = 0, RectY = 0, RectWidth = 800, RectHeight = 600 };
            var ocr = new FakeOcrProvider();
            var engine = new SnapshotEngine(
                new FakeUiaTreeReader(root),
                ocr,
                new FakeWindowResolver(new TargetWindowInfo(0x2001, "Canvas", 1.0, new Rectangle(0, 0, 800, 600))));

            var server = new McpServer(engine, auditLogger: new AuditLogger(tempLog));
            var req = new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = 1,
                ["method"] = "tools/call",
                ["params"] = new JsonObject
                {
                    ["name"] = "get_screen_snapshot",
                    ["arguments"] = new JsonObject { ["ocrMode"] = "auto" },
                },
            };

            JsonObject? resp = server.HandleMessage(req);
            Assert.NotNull(resp);
            Assert.True(File.Exists(tempLog));

            string[] lines = File.ReadAllLines(tempLog);
            Assert.Single(lines);

            using JsonDocument doc = JsonDocument.Parse(lines[0]);
            JsonElement el = doc.RootElement;
            Assert.Equal("get_screen_snapshot", el.GetProperty("tool").GetString());
            Assert.Equal("L2_UIA_OCR", el.GetProperty("tier").GetString());
            Assert.Equal("low_uia", el.GetProperty("ocrTrigger").GetString());
            Assert.True(el.GetProperty("ok").GetBoolean());
        }
        finally
        {
            if (File.Exists(tempLog)) File.Delete(tempLog);
        }
    }

    [Fact]
    public void TakeScreenshot_SchemaExposesAroundElementRegionFirstParams()
    {
        JsonArray tools = JsonSerializer.SerializeToNode(McpServer.GetToolDefinitions())!.AsArray();
        JsonNode? shot = tools.FirstOrDefault(t => t?["name"]?.GetValue<string>() == "take_screenshot");
        Assert.NotNull(shot);

        JsonObject props = shot!["inputSchema"]!["properties"]!.AsObject();
        Assert.True(props.ContainsKey("aroundElementId"));
        Assert.True(props.ContainsKey("snapshotId"));
        Assert.True(props.ContainsKey("padding"));
        Assert.True(props.ContainsKey("region"));
    }
}
