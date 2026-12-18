// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Drawing;
using Xunit;

namespace DesktopUseMcp.Tests;

public class SnapshotEngineTests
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
        public Action? OnGetChildren { get; init; }

        public IEnumerable<IUiaNode> GetChildren()
        {
            OnGetChildren?.Invoke();
            return Children;
        }
    }

    private sealed class FakeUiaTreeReader : IUiaTreeReader
    {
        public FakeUiaNode Root { get; set; }

        public FakeUiaTreeReader(FakeUiaNode root)
        {
            Root = root;
        }

        public IUiaNode GetRoot(long hwnd) => Root;
    }

    private sealed class FakeOcrProvider : IOcrProvider
    {
        public OcrRecognitionResult Result { get; set; } =
            new(OcrProvider.StatusOk, Array.Empty<OcrTextItem>());
        public int CallCount { get; private set; }
        public Rectangle? LastBounds { get; private set; }

        public OcrRecognitionResult Recognize(Rectangle screenBounds)
        {
            CallCount++;
            LastBounds = screenBounds;
            return Result;
        }
    }

    private sealed class FakeWindowResolver : IWindowResolver
    {
        public TargetWindowInfo Target { get; set; }

        public FakeWindowResolver(TargetWindowInfo target)
        {
            Target = target;
        }

        public TargetWindowInfo Resolve(SnapshotOptions options) => Target;
    }

    private static FakeUiaNode Node(
        string role,
        string name,
        int x,
        int y,
        int w,
        int h,
        string value = "",
        bool interactive = false,
        bool offscreen = false,
        bool focusable = false) =>
        new()
        {
            Role = role,
            Name = name,
            Value = value,
            RectX = x,
            RectY = y,
            RectWidth = w,
            RectHeight = h,
            IsOffscreen = offscreen,
            IsKeyboardFocusable = focusable,
        };

    private static TargetWindowInfo Window(
        long hwnd = 0x001A0B2C,
        string title = "设置",
        double dpi = 1.25) =>
        new(hwnd, title, dpi, new Rectangle(0, 0, 800, 600));

    private static SnapshotEngine CreateEngine(
        FakeUiaNode root,
        FakeOcrProvider? ocr = null,
        FakeWindowResolver? windows = null,
        Func<DateTime>? utcNow = null,
        Func<long>? monotonicMs = null) =>
        new(
            new FakeUiaTreeReader(root),
            ocr ?? new FakeOcrProvider(),
            windows ?? new FakeWindowResolver(Window()),
            utcNow,
            monotonicMs);

    [Fact]
    public void GetSnapshot_FormatsCompactTextWithUiaIdsAndValues()
    {
        var root = Node("Window", "设置", 0, 0, 800, 600);
        root.Children.Add(Node("Button", "确认", 800, 500, 80, 40, interactive: true));
        root.Children.Add(Node("Edit", "搜索", 260, 104, 320, 32, value: "", interactive: true));
        SnapshotEngine engine = CreateEngine(root);

        string text = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off" });
        string[] lines = text.Split('\n');

        Assert.Equal(
            "# snapshotId=snap_0001 hwnd=0x001A0B2C title=\"设置\" dpi=1.25 uia=3 ocr=0 truncated=false ocrStatus=off tier=L1_UIA ocrTrigger=off",
            lines[0]);
        Assert.Equal("[1] Window \"设置\" (400, 300) [0,0,800,600]", lines[1]);
        Assert.Equal("[2] Button \"确认\" (840, 520) [800,500,80,40]", lines[2]);
        Assert.Equal("[3] Edit \"搜索\" (420, 120) [260,104,320,32] val=\"\"", lines[3]);
        Assert.Equal(4, lines.Length);
        Assert.NotNull(engine.LastSession);
        Assert.Equal(3, engine.LastSession!.Elements.Count);
    }

    [Fact]
    public void SnapshotOptions_NormalizeClampsBudgetAndOcrMode()
    {
        SnapshotOptions low = new SnapshotOptions
        {
            MaxElements = 0,
            MaxDepth = 0,
            TimeoutMs = 1,
            OcrMode = "bogus",
            MinUiaNodes = -10,
        }.Normalize();

        Assert.Equal(1, low.MaxElements);
        Assert.Equal(1, low.MaxDepth);
        Assert.Equal(200, low.TimeoutMs);
        Assert.Equal("auto", low.OcrMode);
        Assert.Equal(0, low.MinUiaNodes);

        SnapshotOptions high = new SnapshotOptions
        {
            MaxElements = 99999,
            MaxDepth = 999,
            TimeoutMs = 999999,
            OcrMode = "FORCE",
            MinUiaNodes = 99999,
        }.Normalize();

        Assert.Equal(2000, high.MaxElements);
        Assert.Equal(25, high.MaxDepth);
        Assert.Equal(10000, high.TimeoutMs);
        Assert.Equal("force", high.OcrMode);
        Assert.Equal(2000, high.MinUiaNodes);

        Assert.True(SnapshotEngine.TryParseWindowHandle("0x001A0B2C", out long hex));
        Assert.Equal(0x001A0B2CL, hex);
        Assert.True(SnapshotEngine.TryParseWindowHandle("1706796", out long dec));
        Assert.Equal(1706796L, dec);
        Assert.False(SnapshotEngine.TryParseWindowHandle("not-a-handle", out _));
    }

    [Fact]
    public void GetSnapshot_MarksTruncatedWhenMaxElementsReached()
    {
        var root = Node("Window", "Main", 0, 0, 400, 300);
        root.Children.Add(Node("Button", "One", 0, 0, 50, 30));
        root.Children.Add(Node("Button", "Two", 60, 0, 50, 30));
        root.Children.Add(Node("Button", "Three", 120, 0, 50, 30));
        SnapshotEngine engine = CreateEngine(root);

        string text = engine.GetSnapshot(new SnapshotOptions { MaxElements = 2, OcrMode = "off" });

        Assert.Contains("uia=2 ocr=0 truncated=true ocrStatus=off", text);
        Assert.Contains("[1] Window \"Main\"", text);
        Assert.Contains("[2] Button \"One\"", text);
        Assert.DoesNotContain("Button \"Two\"", text);
        Assert.DoesNotContain("Button \"Three\"", text);
    }

    [Fact]
    public void GetSnapshot_RespectsMaxDepthWithoutMarkingTruncated()
    {
        var grandchild = Node("Button", "Deep", 0, 0, 20, 20);
        var child = Node("Button", "Mid", 0, 0, 20, 20);
        child.Children.Add(grandchild);
        var root = Node("Window", "Root", 0, 0, 200, 200);
        root.Children.Add(child);
        SnapshotEngine engine = CreateEngine(root);

        string text = engine.GetSnapshot(new SnapshotOptions { MaxDepth = 1, OcrMode = "off" });

        Assert.Contains("truncated=false", text);
        Assert.Contains("Button \"Mid\"", text);
        Assert.DoesNotContain("Button \"Deep\"", text);
    }

    [Fact]
    public void GetSnapshot_MarksTruncatedWhenTimeoutBudgetExpires()
    {
        long nowMs = 0;
        var root = Node("Window", "Root", 0, 0, 200, 200);
        root.Children.Add(Node("Button", "Child", 0, 0, 20, 20));
        var timedRoot = new FakeUiaNode
        {
            Role = root.Role,
            Name = root.Name,
            RectX = root.RectX,
            RectY = root.RectY,
            RectWidth = root.RectWidth,
            RectHeight = root.RectHeight,
            OnGetChildren = () => nowMs += 250,
        };
        timedRoot.Children.AddRange(root.Children);

        SnapshotEngine engine = CreateEngine(
            timedRoot,
            monotonicMs: () => nowMs);

        string text = engine.GetSnapshot(new SnapshotOptions { TimeoutMs = 200, OcrMode = "off" });

        Assert.Contains("truncated=true", text);
        Assert.Contains("[1] Window \"Root\"", text);
        Assert.DoesNotContain("Button \"Child\"", text);
    }

    [Fact]
    public void GetSnapshot_AutoOcrFusesAndDeduplicatesAgainstUia()
    {
        var root = Node("Window", "搜索", 0, 0, 800, 600);
        var edit = Node("Edit", "Search", 90, 5, 100, 30, value: "Search", interactive: true);
        root.Children.Add(edit);

        var ocr = new FakeOcrProvider
        {
            Result = new OcrRecognitionResult(OcrProvider.StatusOk, new[]
            {
                new OcrTextItem("search", 100, 10, 50, 20),
                new OcrTextItem("Alpha", 300, 400, 30, 20),
                new OcrTextItem("高级选项", 150, 298, 80, 24),
                new OcrTextItem("Zed", 20, 400, 30, 20),
            }),
        };
        SnapshotEngine engine = CreateEngine(root, ocr);

        string text = engine.GetSnapshot(new SnapshotOptions { OcrMode = "auto", MinUiaNodes = 8 });
        string[] lines = text.Split('\n');

        Assert.Equal(1, ocr.CallCount);
        Assert.Contains("uia=2 ocr=3 truncated=false ocrStatus=ok", lines[0]);
        Assert.Equal("[O1] OcrText \"高级选项\" (190, 310) [150,298,80,24]", lines[3]);
        Assert.Equal("[O2] OcrText \"Zed\" (35, 410) [20,400,30,20]", lines[4]);
        Assert.Equal("[O3] OcrText \"Alpha\" (315, 410) [300,400,30,20]", lines[5]);
        Assert.DoesNotContain("OcrText \"search\"", text);

        SnapshotElement ocrElement = engine.ResolveElement("O1");
        Assert.Equal("OcrText", ocrElement.Role);
        Assert.Equal("高级选项", ocrElement.Name);
        Assert.Equal("O1", engine.ResolveElement("o1").Id);
    }

    [Fact]
    public void GetSnapshot_AutoOcrSkipsWhenEnoughUiaNodesAndForceAlwaysRuns()
    {
        var root = Node("Window", "Root", 0, 0, 800, 600);
        for (int i = 0; i < 7; i++)
        {
            root.Children.Add(Node("Button", $"B{i}", i * 30, 120 + i * 30, 20, 20));
        }

        var ocr = new FakeOcrProvider
        {
            Result = new OcrRecognitionResult(OcrProvider.StatusOk, new[]
            {
                new OcrTextItem("Forced OCR", 10, 100, 80, 20),
            }),
        };

        SnapshotEngine engine = CreateEngine(root, ocr);
        string skipped = engine.GetSnapshot(new SnapshotOptions { OcrMode = "auto", MinUiaNodes = 8 });
        Assert.Equal(0, ocr.CallCount);
        Assert.Contains("ocr=0 truncated=false ocrStatus=skipped", skipped);

        string forced = engine.GetSnapshot(new SnapshotOptions { OcrMode = "force", MinUiaNodes = 8 });
        Assert.Equal(1, ocr.CallCount);
        Assert.Contains("[O1] OcrText \"Forced OCR\"", forced);
        Assert.Contains("ocr=1 truncated=false ocrStatus=ok", forced);

        string off = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off", MinUiaNodes = 8 });
        Assert.Equal(1, ocr.CallCount);
        Assert.Contains("ocr=0 truncated=false ocrStatus=off", off);
    }

    [Fact]
    public void GetSnapshot_DegradesToPureUiaWhenLanguagePackMissing()
    {
        var root = Node("Window", "Notepad", 0, 0, 500, 400);
        root.Children.Add(Node("Button", "File", 10, 10, 50, 24));
        var ocr = new FakeOcrProvider
        {
            Result = new OcrRecognitionResult(OcrProvider.StatusUnavailableNoLanguagePack, Array.Empty<OcrTextItem>()),
        };
        SnapshotEngine engine = CreateEngine(root, ocr);

        string text = engine.GetSnapshot(new SnapshotOptions { OcrMode = "auto" });

        Assert.Contains("uia=2 ocr=0 truncated=false ocrStatus=unavailable_no_language_pack", text);
        Assert.Contains("[2] Button \"File\"", text);
    }

    [Fact]
    public void FilterAgainstUia_RemovesOverlapContainmentAndOrdersReadingOrder()
    {
        SnapshotElement button = SnapshotElement.CreateUia("1", "Button", "确认", "", 100, 100, 80, 40, true, 1);
        SnapshotElement edit = SnapshotElement.CreateUia("2", "Edit", "Save", "Save As Dialog", 200, 100, 120, 40, true, 1);

        var items = new[]
        {
            // Overlaps button and matches Name in both directions.
            new OcrTextItem("确认", 110, 110, 40, 20),
            // Overlaps edit and is contained. Case-insensitive.
            new OcrTextItem("save as", 210, 110, 50, 20),
            // Center outside any UIA rect must be kept even if text matches.
            new OcrTextItem("Save", 10, 300, 40, 20),
            // Reading order: top Y first, then left X.
            new OcrTextItem("Beta", 50, 200, 30, 20),
            new OcrTextItem("Alpha", 10, 200, 30, 20),
            new OcrTextItem("   ", 0, 0, 10, 10),
        };

        IReadOnlyList<OcrTextItem> kept = OcrProvider.FilterAgainstUia(items, new[] { button, edit });

        Assert.Equal(new[] { "Alpha", "Beta", "Save" }, kept.Select(i => i.Text).ToArray());
        Assert.False(OcrProvider.HasContainment("  ", "Save"));
        Assert.False(OcrProvider.HasContainment("Save", null));
    }

    [Fact]
    public void DiffFromLast_ReportsAddedRemovedChangedAndSmallJitterIgnored()
    {
        var reader = new FakeUiaTreeReader(BuildDiffRoot(moveX: 200, includeRemove: true, includeAdd: false, jitterX: 100));
        var windows = new FakeWindowResolver(Window());
        var engine = new SnapshotEngine(reader, new FakeOcrProvider(), windows);

        string first = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off" });
        Assert.DoesNotContain("mode=", first);

        reader.Root = BuildDiffRoot(moveX: 206, includeRemove: false, includeAdd: true, jitterX: 104);
        string second = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off", DiffFromLast = true });

        Assert.Contains("mode=diff", second);
        Assert.DoesNotContain("mode=full_fallback", second);
        Assert.Contains("\nADDED\n", second);
        Assert.Contains("[4] Button \"Add\" (420, 420) [400,400,40,40]", second);
        Assert.Contains("\nREMOVED\n", second);
        Assert.Contains("[4] Button \"Remove\" (320, 320) [300,300,40,40]", second);
        Assert.Contains("\nCHANGED\n", second);
        Assert.Contains("[3] Button \"Move\" (220,220)->(226,220)", second);
        Assert.DoesNotContain("Button \"Keep\"", second);
    }

    [Fact]
    public void DiffFromLast_FallsBackToFullOnFirstCallWindowSwitchOrExpiry()
    {
        var reader = new FakeUiaTreeReader(BuildDiffRoot(200, true, false, 100));
        var windows = new FakeWindowResolver(Window());
        DateTime now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var engine = new SnapshotEngine(
            reader,
            new FakeOcrProvider(),
            windows,
            utcNow: () => now);

        string noHistory = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off", DiffFromLast = true });
        Assert.Contains("mode=full_fallback", noHistory);
        Assert.Contains("[1] Window \"Main\"", noHistory);
        Assert.DoesNotContain("\nADDED", noHistory);

        string sameWindow = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off", DiffFromLast = true });
        Assert.Contains("mode=diff", sameWindow);

        windows.Target = Window(hwnd: 0x00ABCDEF, title: "Other");
        reader.Root = BuildDiffRoot(200, true, false, 100);
        string switched = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off", DiffFromLast = true });
        Assert.Contains("mode=full_fallback", switched);
        Assert.Contains("hwnd=0x00ABCDEF", switched);

        now = now.AddMinutes(6);
        string expired = engine.GetSnapshot(new SnapshotOptions { OcrMode = "off", DiffFromLast = true });
        Assert.Contains("mode=full_fallback", expired);
    }

    [Fact]
    public void ResolveElement_ReturnsElementAndThrowsStructuredErrors()
    {
        var root = Node("Window", "Main", 0, 0, 400, 300);
        root.Children.Add(Node("Button", "Ok", 10, 20, 80, 30));
        SnapshotEngine engine = CreateEngine(root);

        SnapshotException noSession = Assert.Throws<SnapshotException>(() => engine.ResolveElement("1"));
        Assert.Equal(SnapshotErrorCodes.StaleSnapshot, noSession.Code);
        Assert.Contains("ERR_STALE_SNAPSHOT", noSession.Message);
        Assert.Contains("get_screen_snapshot", noSession.Message);

        engine.GetSnapshot(new SnapshotOptions { OcrMode = "off" });
        SnapshotElement resolved = engine.ResolveElement("2", "snap_0001");
        Assert.Equal("Button", resolved.Role);
        Assert.Equal("Ok", resolved.Name);
        Assert.Equal(50, resolved.CenterX);
        Assert.Equal(35, resolved.CenterY);

        SnapshotException stale = Assert.Throws<SnapshotException>(() => engine.ResolveElement("2", "snap_9999"));
        Assert.Equal(SnapshotErrorCodes.StaleSnapshot, stale.Code);

        SnapshotException missing = Assert.Throws<SnapshotException>(() => engine.ResolveElement("999", "snap_0001"));
        Assert.Equal(SnapshotErrorCodes.ElementNotFound, missing.Code);
        Assert.Contains("ERR_ELEMENT_NOT_FOUND", missing.Message);
        Assert.Contains("get_screen_snapshot", missing.Message);

        engine.GetSnapshot(new SnapshotOptions { OcrMode = "off" });
        SnapshotException oldSnapshot = Assert.Throws<SnapshotException>(() => engine.ResolveElement("2", "snap_0001"));
        Assert.Equal(SnapshotErrorCodes.StaleSnapshot, oldSnapshot.Code);
    }

    [Theory]
    [InlineData("force", "force")]
    [InlineData("always", "force")]
    [InlineData("ALWAYS", "force")]
    [InlineData("off", "off")]
    [InlineData("auto", "auto")]
    [InlineData("unknown", "auto")]
    [InlineData(null, "auto")]
    public void NormalizeOcrMode_SupportsAlwaysAliasAndDefaultsToAuto(string? input, string expected)
    {
        Assert.Equal(expected, SnapshotOptions.NormalizeOcrMode(input));
    }

    private static FakeUiaNode BuildDiffRoot(int moveX, bool includeRemove, bool includeAdd, int jitterX)
    {
        var root = Node("Window", "Main", 0, 0, 800, 600);
        root.Children.Add(Node("Button", "Keep", jitterX, 100, 40, 40));
        root.Children.Add(Node("Button", "Move", moveX, 200, 40, 40));
        if (includeRemove)
        {
            root.Children.Add(Node("Button", "Remove", 300, 300, 40, 40));
        }

        if (includeAdd)
        {
            root.Children.Add(Node("Button", "Add", 400, 400, 40, 40));
        }

        return root;
    }
}
