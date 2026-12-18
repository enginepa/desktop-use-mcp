// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Runtime.InteropServices;

namespace DesktopUseMcp;

public static class NativeInput
{
    private const int INPUT_MOUSE = 0;
    private const int INPUT_KEYBOARD = 1;

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_HWHEEL = 0x01000;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;

    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public int type;
        public InputUnion u;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public int mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    internal static void SendKeyUp(ushort vk, bool extended)
    {
        var input = new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = vk,
                    dwFlags = KEYEVENTF_KEYUP | (extended ? KEYEVENTF_EXTENDEDKEY : 0),
                }
            }
        };
        SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    internal static void SendMouseUp(string button)
    {
        uint upFlag = (button ?? string.Empty).ToLowerInvariant() switch
        {
            "right" => MOUSEEVENTF_RIGHTUP,
            "middle" => MOUSEEVENTF_MIDDLEUP,
            _ => MOUSEEVENTF_LEFTUP,
        };
        var input = new INPUT
        {
            type = INPUT_MOUSE,
            u = new InputUnion { mi = new MOUSEINPUT { dwFlags = upFlag } }
        };
        SendInput(1, [input], Marshal.SizeOf<INPUT>());
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    public static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    public static void EnsureDpiAwareness()
    {
        // DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = -4
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch { }
    }

    internal static (int normX, int normY) ToAbsoluteVirtualCoord(int x, int y, int vx, int vy, int vw, int vh)
    {
        int safeW = Math.Max(1, vw);
        int safeH = Math.Max(1, vh);
        int nx = (int)Math.Round(((x - vx) * 65535.0) / Math.Max(1, safeW - 1));
        int ny = (int)Math.Round(((y - vy) * 65535.0) / Math.Max(1, safeH - 1));
        return (Math.Clamp(nx, 0, 65535), Math.Clamp(ny, 0, 65535));
    }

    private static (int normX, int normY) ToAbsoluteVirtualCoord(int x, int y)
    {
        int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
        int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);
        return ToAbsoluteVirtualCoord(x, y, vx, vy, vw, vh);
    }

    public static void MoveMouse(int x, int y)
    {
        InputGuard.RunSerialized(() => MoveMouseCore(x, y));
    }

    private static void MoveMouseCore(int x, int y)
    {
        var (nx, ny) = ToAbsoluteVirtualCoord(x, y);
        var input = new INPUT
        {
            type = INPUT_MOUSE,
            u = new InputUnion
            {
                mi = new MOUSEINPUT
                {
                    dx = nx,
                    dy = ny,
                    dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                }
            }
        };
        if (SendInput(1, [input], Marshal.SizeOf<INPUT>()) == 0)
        {
            SetCursorPos(x, y);
        }
    }

    public static void ClickMouse(int x, int y, string button = "left", int clicks = 1)
    {
        InputGuard.RunSerialized(() =>
        {
            try
            {
                MoveMouseCore(x, y);
                Thread.Sleep(25);

                string buttonName = NormalizeMouseButton(button);
                (uint downFlag, uint upFlag) = buttonName switch
                {
                    "right" => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
                    "middle" => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
                    _ => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
                };

                int count = Math.Clamp(clicks, 1, 3);
                for (int i = 0; i < count; i++)
                {
                    var inputs = new INPUT[]
                    {
                        new() { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = downFlag } } },
                        new() { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = upFlag } } },
                    };
                    InputGuard.TrackMouseDown(buttonName);
                    SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
                    InputGuard.TrackMouseUp(buttonName);
                    if (i < count - 1) Thread.Sleep(45);
                }
            }
            finally
            {
                InputGuard.ReleaseAllHeldInputs();
            }
        });
    }

    public static void DragMouse(int startX, int startY, int endX, int endY, string button = "left", int steps = 12)
    {
        InputGuard.RunSerialized(() =>
        {
            try
            {
                MoveMouseCore(startX, startY);
                Thread.Sleep(30);

                string buttonName = NormalizeMouseButton(button);
                (uint downFlag, uint upFlag) = buttonName switch
                {
                    "right" => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
                    "middle" => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
                    _ => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
                };

                var down = new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = downFlag } } };
                InputGuard.TrackMouseDown(buttonName);
                SendInput(1, [down], Marshal.SizeOf<INPUT>());
                Thread.Sleep(30);

                int n = Math.Clamp(steps, 2, 60);
                for (int i = 1; i <= n; i++)
                {
                    int ix = startX + (int)Math.Round((endX - startX) * (i / (double)n));
                    int iy = startY + (int)Math.Round((endY - startY) * (i / (double)n));
                    MoveMouseCore(ix, iy);
                    Thread.Sleep(12);
                }

                var up = new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = upFlag } } };
                SendInput(1, [up], Marshal.SizeOf<INPUT>());
                InputGuard.TrackMouseUp(buttonName);
            }
            finally
            {
                InputGuard.ReleaseAllHeldInputs();
            }
        });
    }

    public static void ScrollMouse(int? x, int? y, int deltaY, int deltaX = 0)
    {
        InputGuard.RunSerialized(() =>
        {
            try
            {
                if (x.HasValue && y.HasValue)
                {
                    MoveMouseCore(x.Value, y.Value);
                    Thread.Sleep(20);
                }

                var list = new List<INPUT>();
                if (deltaY != 0)
                {
                    list.Add(new INPUT
                    {
                        type = INPUT_MOUSE,
                        u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_WHEEL, mouseData = deltaY * 120 } }
                    });
                }
                if (deltaX != 0)
                {
                    list.Add(new INPUT
                    {
                        type = INPUT_MOUSE,
                        u = new InputUnion { mi = new MOUSEINPUT { dwFlags = MOUSEEVENTF_HWHEEL, mouseData = deltaX * 120 } }
                    });
                }
                if (list.Count > 0)
                {
                    SendInput((uint)list.Count, [.. list], Marshal.SizeOf<INPUT>());
                }
            }
            finally
            {
                InputGuard.ReleaseAllHeldInputs();
            }
        });
    }

    public static void TypeUnicodeText(string text, int delayMs = 4)
    {
        InputGuard.RunSerialized(() =>
        {
            try
            {
                for (int i = 0; i < text.Length; i++)
                {
                    char ch = text[i];
                    if (ch == '\r') continue;
                    if (ch == '\n')
                    {
                        SendVirtualKey(0x0D, false);
                        if (delayMs > 0) Thread.Sleep(delayMs);
                        continue;
                    }

                    if (char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        char low = text[++i];
                        var pairInputs = new INPUT[]
                        {
                            new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE } } },
                            new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } },
                            new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = low, dwFlags = KEYEVENTF_UNICODE } } },
                            new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = low, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } },
                        };
                        SendInput((uint)pairInputs.Length, pairInputs, Marshal.SizeOf<INPUT>());
                    }
                    else
                    {
                        var inputs = new INPUT[]
                        {
                            new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE } } },
                            new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } },
                        };
                        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
                    }

                    if (delayMs > 0) Thread.Sleep(delayMs);
                }
            }
            finally
            {
                InputGuard.ReleaseAllHeldInputs();
            }
        });
    }

    public static void PressHotkey(IReadOnlyList<string> keys)
    {
        if (keys.Count == 0) throw new ArgumentException("keys 不能为空");

        var mapped = keys.Select(MapKey).ToList();

        InputGuard.RunSerialized(() =>
        {
            try
            {
                var downs = mapped.Select(k => new INPUT
                {
                    type = INPUT_KEYBOARD,
                    u = new InputUnion
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = k.vk,
                            dwFlags = k.extended ? KEYEVENTF_EXTENDEDKEY : 0,
                        }
                    }
                }).ToArray();

                var ups = mapped.AsEnumerable().Reverse().Select(k => new INPUT
                {
                    type = INPUT_KEYBOARD,
                    u = new InputUnion
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = k.vk,
                            dwFlags = KEYEVENTF_KEYUP | (k.extended ? KEYEVENTF_EXTENDEDKEY : 0),
                        }
                    }
                }).ToArray();

                foreach (var k in mapped)
                {
                    InputGuard.TrackKeyDown(k.vk, k.extended);
                }
                SendInput((uint)downs.Length, downs, Marshal.SizeOf<INPUT>());
                Thread.Sleep(25);
                SendInput((uint)ups.Length, ups, Marshal.SizeOf<INPUT>());
                foreach (var k in mapped)
                {
                    InputGuard.TrackKeyUp(k.vk);
                }
            }
            finally
            {
                InputGuard.ReleaseAllHeldInputs();
            }
        });
    }

    private static void SendVirtualKey(ushort vk, bool extended)
    {
        uint ext = extended ? KEYEVENTF_EXTENDEDKEY : 0;
        var inputs = new INPUT[]
        {
            new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = ext } } },
            new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = ext | KEYEVENTF_KEYUP } } },
        };
        InputGuard.TrackKeyDown(vk, extended);
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        InputGuard.TrackKeyUp(vk);
    }

    private static string NormalizeMouseButton(string? button) =>
        (button ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "right" => "right",
            "middle" => "middle",
            _ => "left",
        };

    internal static (ushort vk, bool extended) MapKey(string raw)
    {
        string k = raw.Trim().ToLowerInvariant();
        if (k.Length == 1)
        {
            char c = k[0];
            if (c is >= 'a' and <= 'z') return ((ushort)char.ToUpperInvariant(c), false);
            if (c is >= '0' and <= '9') return ((ushort)c, false);
        }

        if (k.StartsWith('f') && int.TryParse(k[1..], out int fn) && fn is >= 1 and <= 24)
        {
            return ((ushort)(0x70 + fn - 1), false);
        }

        return k switch
        {
            "ctrl" or "control" or "lctrl" => (0x11, false),
            "rctrl" => (0xA3, true),
            "alt" or "lalt" => (0x12, false),
            "ralt" => (0xA5, true),
            "shift" or "lshift" => (0x10, false),
            "rshift" => (0xA1, false),
            "win" or "lwin" or "meta" or "super" => (0x5B, true),
            "rwin" => (0x5C, true),
            "enter" or "return" => (0x0D, false),
            "esc" or "escape" => (0x1B, false),
            "tab" => (0x09, false),
            "space" => (0x20, false),
            "backspace" or "back" => (0x08, false),
            "delete" or "del" => (0x2E, true),
            "insert" or "ins" => (0x2D, true),
            "home" => (0x24, true),
            "end" => (0x23, true),
            "pageup" or "pgup" => (0x21, true),
            "pagedown" or "pgdn" => (0x22, true),
            "left" => (0x25, true),
            "up" => (0x26, true),
            "right" => (0x27, true),
            "down" => (0x28, true),
            "capslock" => (0x14, false),
            "printscreen" or "prtsc" => (0x2C, true),
            "apps" or "menu" => (0x5D, true),
            "-" or "minus" => (0xBD, false),
            "=" or "plus" or "equal" => (0xBB, false),
            "[" => (0xDB, false),
            "]" => (0xDD, false),
            "\\" => (0xDC, false),
            ";" => (0xBA, false),
            "'" => (0xDE, false),
            "," => (0xBC, false),
            "." => (0xBE, false),
            "/" => (0xBF, false),
            "`" => (0xC0, false),
            _ => throw new ArgumentException($"未知按键名称: {raw}"),
        };
    }
}
