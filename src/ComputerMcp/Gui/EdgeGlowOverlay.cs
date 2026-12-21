// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ComputerMcp.Gui;

/// <summary>
/// Clean-room Windows system accent color edge-glow overlay and user input watchdog.
/// - Reads live Windows DWM accent color (HKCU\Software\Microsoft\Windows\DWM\AccentColor -> DwmGetColorizationColor -> fallback #0078D4).
/// - Renders 4 click-through, non-activating, topmost layered edge strips with smooth inward alpha feathering.
/// - Detects recent physical user mouse/keyboard activity via GetLastInputInfo to yield control (ERR_USER_CONTROL).
/// </summary>
public static class UserInputWatchdog
{
    private const uint DefaultGuardMs = 1500;
    private const uint AgentEchoWindowMs = 180;

    private static long _lastAgentInputTick;
    private static readonly uint ConfiguredGuardMs = ParseGuardMs();

    internal static Func<uint> SystemTickProvider { get; set; } = () => unchecked((uint)Environment.TickCount);
    internal static Func<uint?> LastInputTickProvider { get; set; } = QueryLastInputTick;

    private static uint ParseGuardMs()
    {
        string? raw = Environment.GetEnvironmentVariable("COMPUTER_MCP_USER_GUARD_MS");
        if (string.IsNullOrWhiteSpace(raw)) return DefaultGuardMs;
        return uint.TryParse(raw.Trim(), out uint parsed) ? Math.Min(parsed, 30_000u) : DefaultGuardMs;
    }

    public static void MarkAgentInput()
    {
        Interlocked.Exchange(ref _lastAgentInputTick, SystemTickProvider());
    }

    public static void EnsureUserIdle(bool force = false, uint? overrideGuardMs = null)
    {
        if (force) return;
        uint guardMs = overrideGuardMs ?? ConfiguredGuardMs;
        if (guardMs == 0) return;

        uint? lastInput = LastInputTickProvider();
        if (lastInput is null) return;

        uint now = SystemTickProvider();
        uint idleMs = unchecked(now - lastInput.Value);
        if (idleMs >= guardMs) return;

        uint lastAgent = unchecked((uint)Interlocked.Read(ref _lastAgentInputTick));
        int deltaFromAgent = unchecked((int)(lastInput.Value - lastAgent));
        // If last system input timestamp occurred within the agent echo window around our own SendInput
        // (either slightly before MarkAgentInput or slightly after), allow continuation.
        if (lastAgent != 0 && Math.Abs((long)deltaFromAgent) <= AgentEchoWindowMs) return;

        throw new SnapshotException(
            SnapshotErrorCodes.UserControl,
            $"{SnapshotErrorCodes.UserControl}: 检测到用户正在操作键鼠（距上次输入 {idleMs}ms < 保护窗口 {guardMs}ms），已自动避让不抢焦点。如需强制执行请传 force=true 或等待用户空闲。");
    }

    private static uint? QueryLastInputTick()
    {
        var lii = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        return GetLastInputInfo(ref lii) ? lii.dwTime : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
}

public static class EdgeGlowOverlay
{
    private const int StripThickness = 24;
    private const byte PeakAlpha = 225;
    private const uint WsPopup = 0x80000000;
    private const uint WsExLayered = 0x00080000;
    private const uint WsExTransparent = 0x00000020;
    private const uint WsExTopmost = 0x00000008;
    private const uint WsExToolWindow = 0x00000080;
    private const uint WsExNoActivate = 0x08000000;
    private const int SwShowNoActivate = 4;
    private const int SwHide = 0;
    private const int UlwAlpha = 0x00000002;
    private const byte AcSrcOver = 0x00;
    private const byte AcSrcAlpha = 0x01;
    private const int SmCxScreen = 0;
    private const int SmCyScreen = 1;
    private const uint WmAppPulse = 0x8001;
    private const uint WmTimer = 0x0113;
    private const nuint FadeTimerId = 1;

    private static readonly bool Disabled =
        string.Equals(Environment.GetEnvironmentVariable("COMPUTER_MCP_EDGE_GLOW"), "0", StringComparison.OrdinalIgnoreCase);

    private static readonly object InitLock = new();
    private static Thread? _uiThread;
    private static uint _uiThreadId;
    private static volatile bool _initialized;

    /// <summary>
    /// Reads the live Windows system accent color as (R, G, B).
    /// Priority: HKCU DWM AccentColor (ABGR) -> DwmGetColorizationColor (ARGB) -> fallback #0078D4.
    /// </summary>
    public static (byte R, byte G, byte B) ResolveSystemAccentColor()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            object? val = key?.GetValue("AccentColor");
            if (val is int signed)
            {
                uint abgr = unchecked((uint)signed);
                byte r = (byte)(abgr & 0xFF);
                byte g = (byte)((abgr >> 8) & 0xFF);
                byte b = (byte)((abgr >> 16) & 0xFF);
                if (r + g + b > 24) return (r, g, b);
            }
        }
        catch
        {
            // fall through to DWM API
        }

        try
        {
            if (DwmGetColorizationColor(out uint argb, out _) == 0)
            {
                byte r = (byte)((argb >> 16) & 0xFF);
                byte g = (byte)((argb >> 8) & 0xFF);
                byte b = (byte)(argb & 0xFF);
                if (r + g + b > 24) return (r, g, b);
            }
        }
        catch
        {
            // fall through to default
        }

        return (0x00, 0x78, 0xD4);
    }

    /// <summary>
    /// Lights up the screen-edge accent glow for the given hold duration (ms), then smoothly fades out.
    /// Completely non-blocking, click-through, and focus-free.
    /// </summary>
    public static void Pulse(int holdMs = 1500)
    {
        if (Disabled) return;
        try
        {
            EnsureStarted();
            uint tid = _uiThreadId;
            if (tid != 0)
            {
                PostThreadMessage(tid, WmAppPulse, (nuint)Math.Clamp(holdMs, 200, 10000), 0);
            }
        }
        catch
        {
            // Overlay is purely visual feedback and must never break tool execution.
        }
    }

    private static void EnsureStarted()
    {
        if (_initialized) return;
        lock (InitLock)
        {
            if (_initialized) return;
            using var ready = new ManualResetEventSlim(false);
            _uiThread = new Thread(() => RunOverlayLoop(ready))
            {
                Name = "ComputerMcp.EdgeGlow",
                IsBackground = true,
            };
            _uiThread.SetApartmentState(ApartmentState.STA);
            _uiThread.Start();
            ready.Wait(1500);
            _initialized = true;
        }
    }

    private static void RunOverlayLoop(ManualResetEventSlim ready)
    {
        _uiThreadId = GetCurrentThreadId();
        // Force creation of the thread message queue before signaling ready.
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);

        IntPtr[] strips = CreateEdgeWindows();
        long hideDeadlineMs = 0;
        byte currentOpacity = 0;
        bool visible = false;
        (byte R, byte G, byte B) lastAccent = (0, 0, 0);
        int lastW = 0, lastH = 0;

        ready.Set();

        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            try
            {
                if (msg.message == WmAppPulse)
                {
                    int holdMs = (int)Math.Clamp((long)msg.wParam, 200, 10000);
                    int w = GetSystemMetrics(SmCxScreen);
                    int h = GetSystemMetrics(SmCyScreen);
                    var accent = ResolveSystemAccentColor();

                    if (accent != lastAccent || w != lastW || h != lastH || currentOpacity < 255)
                    {
                        RenderAllStrips(strips, w, h, accent, 255);
                        lastAccent = accent;
                        lastW = w;
                        lastH = h;
                    }

                    currentOpacity = 255;
                    if (!visible)
                    {
                        foreach (IntPtr hwnd in strips)
                        {
                            if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SwShowNoActivate);
                        }
                        visible = true;
                    }

                    hideDeadlineMs = Environment.TickCount64 + holdMs;
                    SetTimer(IntPtr.Zero, FadeTimerId, 40, IntPtr.Zero);
                    continue;
                }

                if (msg.message == WmTimer)
                {
                    if (!visible) continue;
                    long now = Environment.TickCount64;
                    if (now >= hideDeadlineMs)
                    {
                        int next = currentOpacity - 24;
                        if (next <= 0)
                        {
                            currentOpacity = 0;
                            foreach (IntPtr hwnd in strips)
                            {
                                if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SwHide);
                            }
                            visible = false;
                        }
                        else
                        {
                            currentOpacity = (byte)next;
                            RenderAllStrips(strips, lastW, lastH, lastAccent, currentOpacity);
                        }
                    }
                    continue;
                }

                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            catch
            {
                // Keep overlay UI thread alive on transient GDI/display errors
            }
        }
    }

    private static IntPtr[] CreateEdgeWindows()
    {
        IntPtr[] hwnds = new IntPtr[4];
        uint exStyle = WsExLayered | WsExTransparent | WsExTopmost | WsExToolWindow | WsExNoActivate;
        for (int i = 0; i < 4; i++)
        {
            hwnds[i] = CreateWindowEx(
                exStyle,
                "Static",
                string.Empty,
                WsPopup,
                0, 0, 1, 1,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero,
                IntPtr.Zero);
        }
        return hwnds;
    }

    private static void RenderAllStrips(IntPtr[] strips, int screenW, int screenH, (byte R, byte G, byte B) accent, byte masterOpacity)
    {
        if (screenW <= 0 || screenH <= 0) return;
        int t = StripThickness;
        // 0: Top, 1: Bottom, 2: Left, 3: Right
        UpdateStrip(strips[0], 0, 0, screenW, t, EdgeSide.Top, accent, masterOpacity);
        UpdateStrip(strips[1], 0, Math.Max(0, screenH - t), screenW, t, EdgeSide.Bottom, accent, masterOpacity);
        UpdateStrip(strips[2], 0, t, t, Math.Max(1, screenH - t * 2), EdgeSide.Left, accent, masterOpacity);
        UpdateStrip(strips[3], Math.Max(0, screenW - t), t, t, Math.Max(1, screenH - t * 2), EdgeSide.Right, accent, masterOpacity);
    }

    internal enum EdgeSide { Top, Bottom, Left, Right }

    internal static int[] BuildStripPixels(int width, int height, EdgeSide side, (byte R, byte G, byte B) accent, byte masterOpacity)
    {
        int pixelCount = width * height;
        int[] pixels = new int[pixelCount];
        double scale = masterOpacity / 255.0;

        for (int py = 0; py < height; py++)
        {
            for (int px = 0; px < width; px++)
            {
                double distRatio = side switch
                {
                    EdgeSide.Top => (double)py / Math.Max(1, height - 1),
                    EdgeSide.Bottom => (double)(height - 1 - py) / Math.Max(1, height - 1),
                    EdgeSide.Left => (double)px / Math.Max(1, width - 1),
                    EdgeSide.Right => (double)(width - 1 - px) / Math.Max(1, width - 1),
                    _ => 1.0,
                };
                // Smooth luminous falloff from outer screen edge to inner transparent edge
                double falloff = Math.Pow(Math.Clamp(1.0 - distRatio, 0.0, 1.0), 1.6);
                byte a = (byte)Math.Clamp((int)Math.Round(PeakAlpha * falloff * scale), 0, 255);
                byte pr = (byte)((accent.R * a) / 255);
                byte pg = (byte)((accent.G * a) / 255);
                byte pb = (byte)((accent.B * a) / 255);
                uint argb = ((uint)a << 24) | ((uint)pr << 16) | ((uint)pg << 8) | pb;
                pixels[py * width + px] = unchecked((int)argb);
            }
        }

        return pixels;
    }

    private static void UpdateStrip(IntPtr hwnd, int x, int y, int width, int height, EdgeSide side, (byte R, byte G, byte B) accent, byte masterOpacity)
    {
        if (hwnd == IntPtr.Zero || width <= 0 || height <= 0) return;

        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;

        try
        {
            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0, // BI_RGB
                }
            };

            hBitmap = CreateDIBSection(screenDc, ref bmi, 0, out IntPtr bits, IntPtr.Zero, 0);
            if (hBitmap == IntPtr.Zero || bits == IntPtr.Zero) return;

            int[] pixels = BuildStripPixels(width, height, side, accent, masterOpacity);
            Marshal.Copy(pixels, 0, bits, pixels.Length);
            oldBitmap = SelectObject(memDc, hBitmap);

            var ptDst = new POINT { X = x, Y = y };
            var ptSrc = new POINT { X = 0, Y = 0 };
            var size = new SIZE { CX = width, CY = height };
            var blend = new BLENDFUNCTION
            {
                BlendOp = AcSrcOver,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AcSrcAlpha,
            };

            UpdateLayeredWindow(hwnd, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref blend, UlwAlpha);
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero) SelectObject(memDc, oldBitmap);
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int CX; public int CY; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public nuint wParam;
        public nint lParam;
        public uint time;
        public POINT pt;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmGetColorizationColor(out uint pcrColorization, out bool pfOpaqueBlend);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int x, int y, int nWidth, int nHeight, IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint idThread, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern nint DispatchMessage(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern nuint SetTimer(IntPtr hWnd, nuint nIDEvent, uint uElapse, IntPtr lpTimerFunc);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, uint crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
}
