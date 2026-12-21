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
    private const int StripThickness = 48;
    private const byte HaloPeakAlpha = 230;
    private const byte RimPeakAlpha = 255;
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
    private const nuint AnimTimerId = 1;
    private const uint AnimIntervalMs = 40; // ~25 FPS smooth flowing aura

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

    internal readonly record struct GlowPalette(
        (byte R, byte G, byte B) Primary,
        (byte R, byte G, byte B) Cool,
        (byte R, byte G, byte B) Warm);

    /// <summary>
    /// Boosts dark or muted system accent colors into a luminous Apple-Intelligence / HyperOS-style
    /// 3-stop analogous aura palette so the glow stays vivid on both dark and light desktops.
    /// </summary>
    internal static GlowPalette DeriveLuminousPalette((byte R, byte G, byte B) rawAccent)
    {
        var (h, s, l) = RgbToHsl(rawAccent.R, rawAccent.G, rawAccent.B);
        double sat = Math.Clamp(Math.Max(s * 1.25, 0.88), 0.78, 1.0);
        double light = Math.Clamp(Math.Max(l, 0.62), 0.58, 0.70);

        var primary = HslToRgb(h, sat, light);
        var cool = HslToRgb((h - 36.0 + 360.0) % 360.0, Math.Min(1.0, sat + 0.05), Math.Min(0.74, light + 0.04));
        var warm = HslToRgb((h + 44.0) % 360.0, Math.Min(1.0, sat + 0.05), Math.Min(0.74, light + 0.04));
        return new GlowPalette(primary, cool, warm);
    }

    private static (double H, double S, double L) RgbToHsl(byte rByte, byte gByte, byte bByte)
    {
        double r = rByte / 255.0;
        double g = gByte / 255.0;
        double b = bByte / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) * 0.5;
        double d = max - min;
        if (d < 1e-6) return (210.0, 0.0, l);

        double s = l > 0.5 ? d / (2.0 - max - min) : d / (max + min);
        double h;
        if (Math.Abs(max - r) < 1e-6) h = ((g - b) / d) + (g < b ? 6.0 : 0.0);
        else if (Math.Abs(max - g) < 1e-6) h = ((b - r) / d) + 2.0;
        else h = ((r - g) / d) + 4.0;
        h *= 60.0;
        return (h, s, l);
    }

    private static (byte R, byte G, byte B) HslToRgb(double h, double s, double l)
    {
        double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        double x = c * (1.0 - Math.Abs(((h / 60.0) % 2.0) - 1.0));
        double m = l - c * 0.5;
        double r1, g1, b1;
        if (h < 60) (r1, g1, b1) = (c, x, 0);
        else if (h < 120) (r1, g1, b1) = (x, c, 0);
        else if (h < 180) (r1, g1, b1) = (0, c, x);
        else if (h < 240) (r1, g1, b1) = (0, x, c);
        else if (h < 300) (r1, g1, b1) = (x, 0, c);
        else (r1, g1, b1) = (c, 0, x);

        return (
            (byte)Math.Clamp((int)Math.Round((r1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp((int)Math.Round((g1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp((int)Math.Round((b1 + m) * 255.0), 0, 255));
    }

    /// <summary>
    /// Lights up the screen-edge accent glow for the given hold duration (ms), then smoothly fades out.
    /// Completely non-blocking, click-through, and focus-free.
    /// </summary>
    public static void Pulse(int holdMs = 1800)
    {
        if (Disabled) return;
        try
        {
            EnsureStarted();
            uint tid = _uiThreadId;
            if (tid != 0)
            {
                PostThreadMessage(tid, WmAppPulse, (nuint)Math.Clamp(holdMs, 200, 15000), 0);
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
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);

        IntPtr[] strips = CreateEdgeWindows();
        long hideDeadlineMs = 0;
        double currentOpacity = 0.0; // 0..1
        double phase = 0.0;
        bool visible = false;
        GlowPalette palette = DeriveLuminousPalette(ResolveSystemAccentColor());
        int lastW = 0, lastH = 0;

        ready.Set();

        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            try
            {
                if (msg.message == WmAppPulse)
                {
                    int holdMs = (int)Math.Clamp((long)msg.wParam, 200, 15000);
                    lastW = GetSystemMetrics(SmCxScreen);
                    lastH = GetSystemMetrics(SmCyScreen);
                    palette = DeriveLuminousPalette(ResolveSystemAccentColor());

                    if (!visible)
                    {
                        currentOpacity = 0.45; // smooth quick ramp-in
                        RenderAllStrips(strips, lastW, lastH, palette, phase, currentOpacity);
                        foreach (IntPtr hwnd in strips)
                        {
                            if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SwShowNoActivate);
                        }
                        visible = true;
                    }

                    hideDeadlineMs = Math.Max(hideDeadlineMs, Environment.TickCount64 + holdMs);
                    SetTimer(IntPtr.Zero, AnimTimerId, AnimIntervalMs, IntPtr.Zero);
                    continue;
                }

                if (msg.message == WmTimer)
                {
                    if (!visible) continue;
                    long now = Environment.TickCount64;
                    phase += 0.13; // ~1 full flowing rotation every ~1.9s
                    if (phase > Math.PI * 200.0) phase -= Math.PI * 200.0;

                    if (now < hideDeadlineMs)
                    {
                        if (currentOpacity < 1.0)
                        {
                            currentOpacity = Math.Min(1.0, currentOpacity + 0.18);
                        }
                        double breath = 0.88 + 0.12 * Math.Sin(phase * 1.35);
                        RenderAllStrips(strips, lastW, lastH, palette, phase, currentOpacity * breath);
                    }
                    else
                    {
                        currentOpacity -= 0.075; // ~520ms smooth fade-out
                        if (currentOpacity <= 0.0)
                        {
                            currentOpacity = 0.0;
                            foreach (IntPtr hwnd in strips)
                            {
                                if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SwHide);
                            }
                            visible = false;
                            KillTimer(IntPtr.Zero, AnimTimerId);
                        }
                        else
                        {
                            RenderAllStrips(strips, lastW, lastH, palette, phase, currentOpacity);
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

    private static void RenderAllStrips(IntPtr[] strips, int screenW, int screenH, GlowPalette palette, double phase, double masterScale)
    {
        if (screenW <= 0 || screenH <= 0) return;
        int t = Math.Min(StripThickness, Math.Min(screenW / 4, screenH / 4));
        if (t <= 2) return;

        // 0: Top [0..W, 0..T], 1: Bottom [0..W, H-T..H], 2: Left [0..T, T..H-T], 3: Right [W-T..W, T..H-T]
        // Zero overlap; rounded-corner SDF guarantees exact pixel-level continuity across all 4 seams.
        UpdateStrip(strips[0], 0, 0, screenW, t, screenW, screenH, t, palette, phase, masterScale);
        UpdateStrip(strips[1], 0, screenH - t, screenW, t, screenW, screenH, t, palette, phase, masterScale);
        UpdateStrip(strips[2], 0, t, t, screenH - t * 2, screenW, screenH, t, palette, phase, masterScale);
        UpdateStrip(strips[3], screenW - t, t, t, screenH - t * 2, screenW, screenH, t, palette, phase, masterScale);
    }

    /// <summary>
    /// Computes the inward distance from the screen perimeter with smooth circular inner corners
    /// of radius T. Continuous across the y=T and y=H-T seams between Top/Bottom and Left/Right strips.
    /// </summary>
    internal static double ComputeCornerContinuousDistance(int sx, int sy, int screenW, int screenH, int thickness)
    {
        double cx = Math.Min(sx, screenW - 1 - sx);
        double cy = Math.Min(sy, screenH - 1 - sy);

        if (cx < thickness && cy < thickness)
        {
            double dx = thickness - cx;
            double dy = thickness - cy;
            double distToInnerCornerCenter = Math.Sqrt(dx * dx + dy * dy);
            return Math.Max(0.0, thickness - distToInnerCornerCenter);
        }

        return Math.Min(cx, cy);
    }

    private static (byte R, byte G, byte B) SampleFlowColor(double angle, double phase, GlowPalette palette)
    {
        // 3-stop smooth cyclic blend around the screen perimeter
        double w1 = 0.5 + 0.5 * Math.Sin(angle * 2.0 + phase);
        double w2 = 0.5 + 0.5 * Math.Cos(angle * 2.0 - phase * 0.75 + 1.1);
        double w0 = Math.Max(0.15, 1.4 - (w1 + w2) * 0.65);
        double sum = w0 + w1 + w2;
        double r = (palette.Primary.R * w0 + palette.Cool.R * w1 + palette.Warm.R * w2) / sum;
        double g = (palette.Primary.G * w0 + palette.Cool.G * w1 + palette.Warm.G * w2) / sum;
        double b = (palette.Primary.B * w0 + palette.Cool.B * w1 + palette.Warm.B * w2) / sum;
        return (
            (byte)Math.Clamp((int)Math.Round(r), 0, 255),
            (byte)Math.Clamp((int)Math.Round(g), 0, 255),
            (byte)Math.Clamp((int)Math.Round(b), 0, 255));
    }

    internal static int[] BuildStripPixels(
        int offsetX,
        int offsetY,
        int width,
        int height,
        int screenW,
        int screenH,
        int thickness,
        GlowPalette palette,
        double phase,
        double masterScale)
    {
        int pixelCount = width * height;
        int[] pixels = new int[pixelCount];
        double halfW = screenW * 0.5;
        double halfH = screenH * 0.5;
        double invT = 1.0 / Math.Max(1, thickness);
        double clampedScale = Math.Clamp(masterScale, 0.0, 1.0);

        bool horizontal = width >= height;
        var edgeColors = new (byte R, byte G, byte B)[horizontal ? width : height];
        if (horizontal)
        {
            double syMid = offsetY == 0 ? 0.0 : screenH - 1.0;
            for (int px = 0; px < width; px++)
            {
                double angle = Math.Atan2(syMid - halfH, (offsetX + px) - halfW);
                edgeColors[px] = SampleFlowColor(angle, phase, palette);
            }
        }
        else
        {
            double sxMid = offsetX == 0 ? 0.0 : screenW - 1.0;
            for (int py = 0; py < height; py++)
            {
                double angle = Math.Atan2((offsetY + py) - halfH, sxMid - halfW);
                edgeColors[py] = SampleFlowColor(angle, phase, palette);
            }
        }

        for (int py = 0; py < height; py++)
        {
            int sy = offsetY + py;
            int rowOffset = py * width;
            for (int px = 0; px < width; px++)
            {
                int sx = offsetX + px;
                double d = ComputeCornerContinuousDistance(sx, sy, screenW, screenH, thickness);
                double u = d * invT;
                if (u >= 1.0)
                {
                    pixels[rowOffset + px] = 0;
                    continue;
                }

                // Wide luminous halo + crisp white-tinted outer light-tube rim
                double halo = Math.Pow(1.0 - u, 2.15);
                double rim = d <= 6.0 ? Math.Exp(-(d * d) / 10.5) : 0.0;
                double combinedAlpha = Math.Min(1.0, (HaloPeakAlpha / 255.0) * halo + (RimPeakAlpha / 255.0) * rim * 0.65);
                byte a = (byte)Math.Clamp((int)Math.Round(combinedAlpha * clampedScale * 255.0), 0, 255);
                if (a == 0)
                {
                    pixels[rowOffset + px] = 0;
                    continue;
                }

                var col = horizontal ? edgeColors[px] : edgeColors[py];
                double whiteMix = rim * 0.48;
                double cr = col.R + (255.0 - col.R) * whiteMix;
                double cg = col.G + (255.0 - col.G) * whiteMix;
                double cb = col.B + (255.0 - col.B) * whiteMix;

                // Premultiplied BGRA for UpdateLayeredWindow (AC_SRC_ALPHA)
                byte pr = (byte)Math.Clamp((int)Math.Round((cr * a) / 255.0), 0, 255);
                byte pg = (byte)Math.Clamp((int)Math.Round((cg * a) / 255.0), 0, 255);
                byte pb = (byte)Math.Clamp((int)Math.Round((cb * a) / 255.0), 0, 255);
                uint argb = ((uint)a << 24) | ((uint)pr << 16) | ((uint)pg << 8) | pb;
                pixels[rowOffset + px] = unchecked((int)argb);
            }
        }

        return pixels;
    }

    private static void UpdateStrip(
        IntPtr hwnd,
        int x,
        int y,
        int width,
        int height,
        int screenW,
        int screenH,
        int thickness,
        GlowPalette palette,
        double phase,
        double masterScale)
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

            int[] pixels = BuildStripPixels(x, y, width, height, screenW, screenH, thickness, palette, phase, masterScale);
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
    [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hWnd, nuint uIDEvent);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, uint crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFO pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
}
