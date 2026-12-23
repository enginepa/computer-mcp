// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Runtime.InteropServices;

namespace ComputerMcp.Gui;

public interface IClipboardAccessor
{
    bool HasNonTextData();
    bool ContainsText();
    string? GetText();
    void SetText(string text);
    void Clear();
}

public static class NativeInput
{
    public sealed record TypeTextResult(
        string EffectiveMode,
        bool UsedClipboard,
        bool ClipboardPreserved);

    public const int AutoPasteLengthThreshold = 80;
    public const int DefaultPostPasteDelayMs = 150;

    internal static readonly IClipboardAccessor DefaultClipboard = new WinFormsClipboardAccessor();

    private sealed class WinFormsClipboardAccessor : IClipboardAccessor
    {
        public bool HasNonTextData()
        {
            if (System.Windows.Forms.Clipboard.ContainsImage()) return true;
            if (System.Windows.Forms.Clipboard.ContainsFileDropList()) return true;
            if (System.Windows.Forms.Clipboard.ContainsAudio()) return true;
            var data = System.Windows.Forms.Clipboard.GetDataObject();
            if (data is null) return false;
            string[] formats = data.GetFormats(autoConvert: false);
            if (formats.Length == 0) return false;
            foreach (string fmt in formats)
            {
                if (!IsPlainTextFormat(fmt))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsPlainTextFormat(string format) =>
            string.Equals(format, System.Windows.Forms.DataFormats.Text, StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, System.Windows.Forms.DataFormats.UnicodeText, StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, System.Windows.Forms.DataFormats.OemText, StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, "Locale", StringComparison.OrdinalIgnoreCase)
            || string.Equals(format, "System.String", StringComparison.OrdinalIgnoreCase);

        public bool ContainsText() => System.Windows.Forms.Clipboard.ContainsText();

        public string? GetText() =>
            System.Windows.Forms.Clipboard.ContainsText() ? System.Windows.Forms.Clipboard.GetText() : null;

        public void SetText(string text) => SetClipboardTextWithRetry(text);

        public void Clear() => System.Windows.Forms.Clipboard.Clear();
    }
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
    private const uint KEYEVENTF_SCANCODE = 0x0008;
    private const uint MAPVK_VK_TO_VSC = 0;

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

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);

    internal static ushort VkToScanCode(ushort vk) => (ushort)MapVirtualKeyW(vk, MAPVK_VK_TO_VSC);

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
                    wScan = VkToScanCode(vk),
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

    public static void ClickMouse(int x, int y, string button = "left", int clicks = 1, int holdMs = 35)
    {
        int clampedHoldMs = Math.Clamp(holdMs, 0, 500);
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
                    var down = new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = downFlag } } };
                    var up = new INPUT { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = upFlag } } };
                    InputGuard.TrackMouseDown(buttonName);
                    if (clampedHoldMs > 0)
                    {
                        SendInput(1, [down], Marshal.SizeOf<INPUT>());
                        Thread.Sleep(clampedHoldMs);
                        SendInput(1, [up], Marshal.SizeOf<INPUT>());
                    }
                    else
                    {
                        SendInput(2, [down, up], Marshal.SizeOf<INPUT>());
                    }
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

    public static void TypeText(string text, string mode = "unicode", int delayMs = 4, int settleMs = 60)
    {
        string normalized = NormalizeTypeMode(mode);
        switch (normalized)
        {
            case "scancode":
                TypeScancodeText(text, Math.Max(delayMs, 6), settleMs);
                break;
            case "clipboard":
                PasteTextViaClipboard(text, settleMs);
                break;
            default:
                TypeUnicodeText(text, delayMs);
                break;
        }
    }

    internal static string NormalizeTypeMode(string? mode) =>
        (mode ?? "unicode").Trim().ToLowerInvariant() switch
        {
            "" or "unicode" => "unicode",
            "scancode" or "scan" or "vk" => "scancode",
            "clipboard" or "paste" => "clipboard",
            _ => throw new ArgumentException($"不支持的输入模式: {mode}（可选: unicode, scancode, clipboard）"),
        };

    internal static string NormalizePasteMode(string? pasteMode) =>
        (pasteMode ?? "typing").Trim().ToLowerInvariant() switch
        {
            "" or "typing" => "typing",
            "clipboard" or "paste" => "clipboard",
            "auto" => "auto",
            _ => throw new ArgumentException($"不支持的 pasteMode: {pasteMode}（可选: typing, clipboard, auto）"),
        };

    internal static bool ShouldAutoPaste(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        if (text.Length >= AutoPasteLengthThreshold) return true;
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch is '\n' or '\r' || ch > 0x7F) return true;
        }
        return false;
    }

    public static void TypeScancodeText(string text, int delayMs = 8, int settleMs = 60)
    {
        int clampedSettle = settleMs > 0 ? Math.Clamp(settleMs, 20, 500) : 0;
        InputGuard.RunSerialized(() =>
        {
            try
            {
                for (int i = 0; i < text.Length; i++)
                {
                    char ch = text[i];
                    if (ch == '\r') continue;

                    if (TryMapAsciiToKeyStroke(ch, out ushort vk, out bool shift))
                    {
                        SendScanKeyStroke(vk, shift);
                    }
                    else
                    {
                        // Non-ASCII fallback to Unicode SendInput
                        var inputs = new INPUT[]
                        {
                            new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE } } },
                            new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP } } },
                        };
                        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
                    }

                    if (delayMs > 0) Thread.Sleep(delayMs);
                }

                if (text.Length > 0 && clampedSettle > 0)
                {
                    Thread.Sleep(clampedSettle);
                }
            }
            finally
            {
                InputGuard.ReleaseAllHeldInputs();
            }
        });
    }

    public static TypeTextResult PasteTextAtomically(
        string text,
        IClipboardAccessor clipboard,
        Action pasteHotkey,
        Action<string> fallbackUnicodeType,
        Action<int>? sleepMs = null,
        int postPasteDelayMs = DefaultPostPasteDelayMs,
        int settleMs = 60,
        bool runOnSta = false)
    {
        Action<int> sleep = sleepMs ?? Thread.Sleep;
        Action<Action> marshal = runOnSta ? RunOnStaThread : static a => a();
        int clampedSettle = Math.Clamp(settleMs, 0, 500);
        int clampedPostPaste = Math.Clamp(postPasteDelayMs, 0, 2000);

        bool hasNonText = false;
        bool hadText = false;
        string? originalText = null;

        marshal(() =>
        {
            if (clipboard.HasNonTextData())
            {
                hasNonText = true;
                return;
            }
            if (clipboard.ContainsText())
            {
                hadText = true;
                originalText = clipboard.GetText();
            }
        });

        if (hasNonText)
        {
            fallbackUnicodeType(text);
            return new TypeTextResult("unicode_fallback", UsedClipboard: false, ClipboardPreserved: true);
        }

        try
        {
            marshal(() => clipboard.SetText(text));
            if (clampedSettle > 0) sleep(clampedSettle);
            pasteHotkey();
            if (clampedPostPaste > 0) sleep(clampedPostPaste);
        }
        finally
        {
            try
            {
                marshal(() =>
                {
                    if (hadText && originalText is not null)
                    {
                        clipboard.SetText(originalText);
                    }
                    else
                    {
                        clipboard.Clear();
                    }
                });
            }
            catch
            {
                // Best-effort clipboard restore
            }
        }

        return new TypeTextResult("clipboard", UsedClipboard: true, ClipboardPreserved: true);
    }

    public static void PasteTextViaClipboard(string text, int settleMs = 60)
    {
        int clampedSettle = Math.Clamp(settleMs, 20, 500);
        InputGuard.RunSerialized(() =>
        {
            try
            {
                PasteTextAtomically(
                    text,
                    DefaultClipboard,
                    () => PressHotkeyCore([MapKey("ctrl"), MapKey("v")], useScancode: false),
                    t => TypeUnicodeText(t, 4),
                    Thread.Sleep,
                    DefaultPostPasteDelayMs,
                    clampedSettle,
                    runOnSta: true);
            }
            finally
            {
                InputGuard.ReleaseAllHeldInputs();
            }
        });
    }

    private static void SetClipboardTextWithRetry(string text)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                System.Windows.Forms.Clipboard.SetText(text);
                return;
            }
            catch (ExternalException) when (attempt < 4)
            {
                Thread.Sleep(25);
            }
        }
    }

    private static void RunOnStaThread(Action action)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            action();
            return;
        }

        Exception? captured = null;
        var t = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { captured = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        t.Join(3000);
        if (captured is not null)
        {
            throw new InvalidOperationException($"剪贴板操作失败: {captured.Message}", captured);
        }
    }

    private static void SendScanKeyStroke(ushort vk, bool shift)
    {
        ushort scan = VkToScanCode(vk);
        ushort shiftScan = VkToScanCode(0x10);
        var list = new List<INPUT>(4);

        if (shift)
        {
            InputGuard.TrackKeyDown(0x10, false);
            list.Add(new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = shiftScan, dwFlags = KEYEVENTF_SCANCODE } }
            });
        }

        InputGuard.TrackKeyDown(vk, false);
        list.Add(new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = scan, dwFlags = KEYEVENTF_SCANCODE } }
        });
        list.Add(new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = scan, dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP } }
        });

        if (shift)
        {
            list.Add(new INPUT
            {
                type = INPUT_KEYBOARD,
                u = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = shiftScan, dwFlags = KEYEVENTF_SCANCODE | KEYEVENTF_KEYUP } }
            });
        }

        SendInput((uint)list.Count, [.. list], Marshal.SizeOf<INPUT>());
        InputGuard.TrackKeyUp(vk);
        if (shift) InputGuard.TrackKeyUp(0x10);
    }

    internal static bool TryMapAsciiToKeyStroke(char ch, out ushort vk, out bool shift)
    {
        shift = false;
        if (ch is >= 'a' and <= 'z') { vk = (ushort)char.ToUpperInvariant(ch); return true; }
        if (ch is >= 'A' and <= 'Z') { vk = (ushort)ch; shift = true; return true; }
        if (ch is >= '0' and <= '9') { vk = (ushort)ch; return true; }

        switch (ch)
        {
            case ' ': vk = 0x20; return true;
            case '\n': vk = 0x0D; return true;
            case '\t': vk = 0x09; return true;
            case '-': vk = 0xBD; return true;
            case '_': vk = 0xBD; shift = true; return true;
            case '=': vk = 0xBB; return true;
            case '+': vk = 0xBB; shift = true; return true;
            case '[': vk = 0xDB; return true;
            case '{': vk = 0xDB; shift = true; return true;
            case ']': vk = 0xDD; return true;
            case '}': vk = 0xDD; shift = true; return true;
            case '\\': vk = 0xDC; return true;
            case '|': vk = 0xDC; shift = true; return true;
            case ';': vk = 0xBA; return true;
            case ':': vk = 0xBA; shift = true; return true;
            case '\'': vk = 0xDE; return true;
            case '"': vk = 0xDE; shift = true; return true;
            case ',': vk = 0xBC; return true;
            case '<': vk = 0xBC; shift = true; return true;
            case '.': vk = 0xBE; return true;
            case '>': vk = 0xBE; shift = true; return true;
            case '/': vk = 0xBF; return true;
            case '?': vk = 0xBF; shift = true; return true;
            case '`': vk = 0xC0; return true;
            case '~': vk = 0xC0; shift = true; return true;
            case '!': vk = (ushort)'1'; shift = true; return true;
            case '@': vk = (ushort)'2'; shift = true; return true;
            case '#': vk = (ushort)'3'; shift = true; return true;
            case '$': vk = (ushort)'4'; shift = true; return true;
            case '%': vk = (ushort)'5'; shift = true; return true;
            case '^': vk = (ushort)'6'; shift = true; return true;
            case '&': vk = (ushort)'7'; shift = true; return true;
            case '*': vk = (ushort)'8'; shift = true; return true;
            case '(': vk = (ushort)'9'; shift = true; return true;
            case ')': vk = (ushort)'0'; shift = true; return true;
            default:
                vk = 0;
                return false;
        }
    }

    public static void PressHotkey(IReadOnlyList<string> keys, bool useScancode = false)
    {
        if (keys.Count == 0) throw new ArgumentException("keys 不能为空");

        var mapped = keys.Select(MapKey).ToList();

        InputGuard.RunSerialized(() =>
        {
            try
            {
                PressHotkeyCore(mapped, useScancode);
            }
            finally
            {
                InputGuard.ReleaseAllHeldInputs();
            }
        });
    }

    private static void PressHotkeyCore(IReadOnlyList<(ushort vk, bool extended)> mapped, bool useScancode)
    {
        var downs = mapped.Select(k => new INPUT
        {
            type = INPUT_KEYBOARD,
            u = new InputUnion
            {
                ki = new KEYBDINPUT
                {
                    wVk = useScancode ? (ushort)0 : k.vk,
                    wScan = VkToScanCode(k.vk),
                    dwFlags = (useScancode ? KEYEVENTF_SCANCODE : 0) | (k.extended ? KEYEVENTF_EXTENDEDKEY : 0),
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
                    wVk = useScancode ? (ushort)0 : k.vk,
                    wScan = VkToScanCode(k.vk),
                    dwFlags = (useScancode ? KEYEVENTF_SCANCODE : 0) | KEYEVENTF_KEYUP | (k.extended ? KEYEVENTF_EXTENDEDKEY : 0),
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
