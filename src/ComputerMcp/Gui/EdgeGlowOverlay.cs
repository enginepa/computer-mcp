// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ComputerMcp.Gui;

/// <summary>
/// Clean-room Windows DWM accent-color ambient edge-glow overlay and user input watchdog.
/// - Reads live Windows DWM accent color (HKCU\Software\Microsoft\Windows\DWM\AccentColor -> DwmGetColorizationColor -> fallback #0078D4).
/// - Renders 4 non-overlapping click-through, non-activating, topmost layered edge strips with
///   resolution-adaptive soft wide bloom (~44-72px) and cohesive DWM-accent luminous marquee flow (~50 FPS).
/// - Detects recent physical user mouse/keyboard activity via GetLastInputInfo to yield control (ERR_USER_CONTROL).
/// </summary>
public static class UserInputWatchdog
{
    // Disabled by default (0ms) so human mouse/keyboard activity does not interrupt AI execution.
    // Users who want automatic yield-on-human-input can opt in via COMPUTER_MCP_USER_GUARD_MS (e.g. 1500).
    private const uint DefaultGuardMs = 0;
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
    private const uint WmAppPulse = 0x8000 + 1;
    private const uint WmTimer = 0x0113;
    private const nuint AnimTimerId = 1;
    private const uint AnimIntervalMs = 20; // ~50 FPS smooth ambient glide

    private static readonly bool Enabled = ParseEnabled();
    private static readonly object StartLock = new();
    private static uint _uiThreadId;
    private static bool _started;

    internal readonly record struct GlowPalette(
        (byte R, byte G, byte B) DeepAccent,
        (byte R, byte G, byte B) Primary,
        (byte R, byte G, byte B) CoolShimmer,
        (byte R, byte G, byte B) BrightCore);

    private static bool ParseEnabled()
    {
        string? raw = Environment.GetEnvironmentVariable("COMPUTER_MCP_EDGE_GLOW");
        if (string.IsNullOrWhiteSpace(raw)) return true;
        string v = raw.Trim().ToLowerInvariant();
        return v is not ("0" or "false" or "off" or "no");
    }

    private const int QunsRunningD3DFullScreen = 3;

    public static bool IsExclusiveD3DFullscreen()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            return SHQueryUserNotificationState(out int state) == 0 && state == QunsRunningD3DFullScreen;
        }
        catch
        {
            return false;
        }
    }

    public static void Pulse(int holdMs = 1400)
    {
        if (!Enabled || !ComputerMcp.Core.RuntimeSettings.Current.EdgeGlowEnabled || !OperatingSystem.IsWindows() || IsExclusiveD3DFullscreen()) return;
        EnsureStarted();
        uint tid = Volatile.Read(ref _uiThreadId);
        if (tid != 0)
        {
            PostThreadMessage(tid, WmAppPulse, (nuint)Math.Clamp(holdMs, 200, 15000), IntPtr.Zero);
        }
    }

    public static (byte R, byte G, byte B) ResolveSystemAccentColor()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int abgrInt)
            {
                uint abgr = unchecked((uint)abgrInt);
                byte r = (byte)(abgr & 0xFF);
                byte g = (byte)((abgr >> 8) & 0xFF);
                byte b = (byte)((abgr >> 16) & 0xFF);
                if (r + g + b > 24) return (r, g, b);
            }
        }
        catch { }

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
        catch { }

        return (0x00, 0x78, 0xD4); // Windows fluent blue fallback
    }

    /// <summary>
    /// Derives a cohesive monochromatic + cool-analogous luminous palette strictly anchored
    /// to the live Windows DWM accent hue (boosting dark accents into soft ambient glow range).
    /// </summary>
    internal static GlowPalette DeriveLuminousPalette((byte R, byte G, byte B) accent)
    {
        var (h, s, l) = RgbToHsl(accent.R, accent.G, accent.B);
        double baseSat = Math.Clamp(Math.Max(s, 0.76), 0.76, 0.92);
        double primaryLit = Math.Clamp(l < 0.52 ? 0.60 : l, 0.56, 0.66);

        var deep = HslToRgb(h, baseSat, Math.Max(0.46, primaryLit - 0.12));
        var primary = HslToRgb(h, Math.Min(0.96, baseSat + 0.08), primaryLit);
        var coolShimmer = HslToRgb((h + 338.0) % 360.0, Math.Min(0.95, baseSat + 0.06), Math.Min(0.76, primaryLit + 0.12));
        var brightCore = HslToRgb((h + 12.0) % 360.0, Math.Clamp(baseSat * 0.85, 0.65, 0.85), 0.86);
        return new GlowPalette(deep, primary, coolShimmer, brightCore);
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
        if (max == r) h = ((g - b) / d + (g < b ? 6.0 : 0.0)) * 60.0;
        else if (max == g) h = ((b - r) / d + 2.0) * 60.0;
        else h = ((r - g) / d + 4.0) * 60.0;
        return (h, s, l);
    }

    private static (byte R, byte G, byte B) HslToRgb(double h, double s, double l)
    {
        double c = (1.0 - Math.Abs(2.0 * l - 1.0)) * s;
        double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        double m = l - c * 0.5;
        double r1, g1, b1;
        if (h < 60) { r1 = c; g1 = x; b1 = 0; }
        else if (h < 120) { r1 = x; g1 = c; b1 = 0; }
        else if (h < 180) { r1 = 0; g1 = c; b1 = x; }
        else if (h < 240) { r1 = 0; g1 = x; b1 = c; }
        else if (h < 300) { r1 = x; g1 = 0; b1 = c; }
        else { r1 = c; g1 = 0; b1 = x; }

        return (
            (byte)Math.Clamp((int)Math.Round((r1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp((int)Math.Round((g1 + m) * 255.0), 0, 255),
            (byte)Math.Clamp((int)Math.Round((b1 + m) * 255.0), 0, 255));
    }

    private static void EnsureStarted()
    {
        if (_started) return;
        lock (StartLock)
        {
            if (_started) return;
            using var ready = new ManualResetEventSlim(false);
            var thread = new Thread(() => OverlayThreadMain(ready))
            {
                IsBackground = true,
                Name = "ComputerMcp.EdgeGlowOverlay"
            };
            thread.Start();
            ready.Wait(1500);
            _started = true;
        }
    }

    private static void OverlayThreadMain(ManualResetEventSlim ready)
    {
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        Volatile.Write(ref _uiThreadId, GetCurrentThreadId());

        IntPtr[] strips = CreateEdgeWindows();
        int[]?[] buffers = new int[4][];
        ready.Set();

        long hideDeadlineMs = 0;
        bool visible = false;
        int lastW = 0, lastH = 0;
        double phase = 0.0;
        double currentOpacity = 0.0;
        GlowPalette palette = DeriveLuminousPalette(ResolveSystemAccentColor());

        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            try
            {
                if (msg.message == WmAppPulse)
                {
                    if (IsExclusiveD3DFullscreen())
                    {
                        if (visible)
                        {
                            foreach (IntPtr hwnd in strips)
                            {
                                if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SwHide);
                            }
                            visible = false;
                            currentOpacity = 0.0;
                            KillTimer(IntPtr.Zero, AnimTimerId);
                        }
                        continue;
                    }
                    int holdMs = (int)Math.Clamp((long)msg.wParam, 200, 15000);
                    lastW = GetSystemMetrics(SmCxScreen);
                    lastH = GetSystemMetrics(SmCyScreen);
                    palette = DeriveLuminousPalette(ResolveSystemAccentColor());

                    if (!visible)
                    {
                        currentOpacity = 0.28; // gentle silky fade-in
                        RenderAllStrips(strips, buffers, lastW, lastH, palette, phase, currentOpacity);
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
                    if (IsExclusiveD3DFullscreen())
                    {
                        foreach (IntPtr hwnd in strips)
                        {
                            if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SwHide);
                        }
                        visible = false;
                        currentOpacity = 0.0;
                        KillTimer(IntPtr.Zero, AnimTimerId);
                        continue;
                    }
                    long now = Environment.TickCount64;
                    // ~0.0062 per 20ms frame => calm ~3.2s per full clockwise revolution
                    phase += 0.0062;
                    if (phase > 1000.0) phase -= 1000.0;

                    if (now < hideDeadlineMs)
                    {
                        if (currentOpacity < 1.0)
                        {
                            currentOpacity = Math.Min(1.0, currentOpacity + 0.09);
                        }
                        RenderAllStrips(strips, buffers, lastW, lastH, palette, phase, currentOpacity);
                    }
                    else
                    {
                        currentOpacity -= 0.038; // ~520ms silky fade-out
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
                            RenderAllStrips(strips, buffers, lastW, lastH, palette, phase, currentOpacity);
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

    internal static int ResolveStripThickness(int screenW, int screenH)
    {
        int adaptive = Math.Clamp(screenH / 18, 44, 72);
        return Math.Min(adaptive, Math.Min(screenW / 4, screenH / 4));
    }

    private static void RenderAllStrips(
        IntPtr[] strips,
        int[]?[] buffers,
        int screenW,
        int screenH,
        GlowPalette palette,
        double phase,
        double masterScale)
    {
        if (screenW <= 0 || screenH <= 0) return;
        int t = ResolveStripThickness(screenW, screenH);
        if (t <= 2) return;

        // 4 non-overlapping strips:
        // 0: Top [0..W, 0..T], 1: Bottom [0..W, H-T..H], 2: Left [0..T, T..H-T], 3: Right [W-T..W, T..H-T]
        UpdateStrip(strips[0], ref buffers[0], 0, 0, screenW, t, screenW, screenH, t, palette, phase, masterScale);
        UpdateStrip(strips[1], ref buffers[1], 0, screenH - t, screenW, t, screenW, screenH, t, palette, phase, masterScale);
        UpdateStrip(strips[2], ref buffers[2], 0, t, t, screenH - t * 2, screenW, screenH, t, palette, phase, masterScale);
        UpdateStrip(strips[3], ref buffers[3], screenW - t, t, t, screenH - t * 2, screenW, screenH, t, palette, phase, masterScale);
    }

    /// <summary>
    /// Computes the exact inward distance from the nearest screen bezel edge.
    /// Continuous across the y=T and y=H-T seams between Top/Bottom and Left/Right strips,
    /// with crisp mitered corners and zero solid corner-wedge artifacts.
    /// </summary>
    internal static double ComputeCornerContinuousDistance(int sx, int sy, int screenW, int screenH, int thickness)
    {
        double cx = Math.Min(sx, screenW - 1 - sx);
        double cy = Math.Min(sy, screenH - 1 - sy);
        return Math.Max(0.0, Math.Min(cx, cy));
    }

    /// <summary>
    /// Computes normalized clockwise perimeter arc-length coordinate in [0, 1) for constant-speed flow
    /// around widescreen monitors without aspect-ratio distortion.
    /// </summary>
    internal static double ComputePerimeterT(int sx, int sy, int screenW, int screenH)
    {
        int dTop = sy;
        int dBottom = screenH - 1 - sy;
        int dLeft = sx;
        int dRight = screenW - 1 - sx;
        double perimeter = 2.0 * (screenW + screenH);

        double arc;
        if (dTop <= dLeft && dTop <= dRight && dTop <= dBottom)
        {
            arc = sx;
        }
        else if (dRight <= dTop && dRight <= dBottom && dRight <= dLeft)
        {
            arc = screenW + sy;
        }
        else if (dBottom <= dLeft && dBottom <= dRight)
        {
            arc = screenW + screenH + (screenW - 1 - sx);
        }
        else
        {
            arc = 2.0 * screenW + screenH + (screenH - 1 - sy);
        }

        double t = arc / perimeter;
        return t - Math.Floor(t);
    }

    internal static (byte R, byte G, byte B) SampleAccentFlowColor(double tPerim, double phase, GlowPalette palette, double energy)
    {
        // Smooth analogous shimmer wave anchored strictly to the Windows DWM accent palette
        double shimmer = 0.5 + 0.5 * Math.Sin((tPerim * 2.0 - phase * 1.15) * Math.PI * 2.0);
        // Base blends DeepAccent -> Primary -> CoolShimmer
        double br = palette.DeepAccent.R + (palette.Primary.R - palette.DeepAccent.R) * (0.45 + 0.55 * energy);
        double bg = palette.DeepAccent.G + (palette.Primary.G - palette.DeepAccent.G) * (0.45 + 0.55 * energy);
        double bb = palette.DeepAccent.B + (palette.Primary.B - palette.DeepAccent.B) * (0.45 + 0.55 * energy);

        double coolMix = shimmer * 0.42;
        br += (palette.CoolShimmer.R - br) * coolMix;
        bg += (palette.CoolShimmer.G - bg) * coolMix;
        bb += (palette.CoolShimmer.B - bb) * coolMix;

        // Luminous traveling crest shifts gently toward BrightCore (soft accent-tinted white)
        double crestLift = Math.Pow(Math.Clamp((energy - 0.35) / 0.65, 0.0, 1.0), 1.6) * 0.58;
        br += (palette.BrightCore.R - br) * crestLift;
        bg += (palette.BrightCore.G - bg) * crestLift;
        bb += (palette.BrightCore.B - bb) * crestLift;

        return (
            (byte)Math.Clamp((int)Math.Round(br), 0, 255),
            (byte)Math.Clamp((int)Math.Round(bg), 0, 255),
            (byte)Math.Clamp((int)Math.Round(bb), 0, 255));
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
        double masterScale,
        int[]? reuseBuffer = null)
    {
        int pixelCount = width * height;
        int[] pixels = reuseBuffer is not null && reuseBuffer.Length == pixelCount
            ? reuseBuffer
            : new int[pixelCount];
        double clampedScale = Math.Clamp(masterScale, 0.0, 1.0);
        const double twoPi = Math.PI * 2.0;

        bool horizontal = width >= height;
        int mainLen = horizontal ? width : height;
        var axisColors = new (byte R, byte G, byte B)[mainLen];
        var axisThickness = new double[mainLen];
        var axisEnergy = new double[mainLen];

        for (int i = 0; i < mainLen; i++)
        {
            int sxEdge = horizontal ? offsetX + i : (offsetX == 0 ? 0 : screenW - 1);
            int syEdge = horizontal ? (offsetY == 0 ? 0 : screenH - 1) : offsetY + i;
            double tPerim = ComputePerimeterT(sxEdge, syEdge, screenW, screenH);
            ComputeWaveAtPerimeter(tPerim, phase, thickness, palette, twoPi, out var col, out double localThick, out double energy);
            axisColors[i] = col;
            axisThickness[i] = localThick;
            axisEnergy[i] = energy;
        }

        for (int py = 0; py < height; py++)
        {
            int sy = offsetY + py;
            int rowOffset = py * width;
            int dyMin = Math.Min(sy, screenH - 1 - sy);

            for (int px = 0; px < width; px++)
            {
                int sx = offsetX + px;
                int dxMin = Math.Min(sx, screenW - 1 - sx);
                double d = dxMin < dyMin ? dxMin : dyMin;

                (byte R, byte G, byte B) col;
                double localThick;
                double energy;

                // In corner squares, sample exact per-pixel perimeter T for seamless corner flow
                if (dxMin < thickness && dyMin < thickness)
                {
                    double tPerim = ComputePerimeterT(sx, sy, screenW, screenH);
                    ComputeWaveAtPerimeter(tPerim, phase, thickness, palette, twoPi, out col, out localThick, out energy);
                }
                else
                {
                    int idx = horizontal ? px : py;
                    col = axisColors[idx];
                    localThick = axisThickness[idx];
                    energy = axisEnergy[idx];
                }

                double u = d / localThick;
                if (u >= 1.0)
                {
                    pixels[rowOffset + px] = 0;
                    continue;
                }

                // Wide, silky ambient glass-bloom diffusion (no harsh 2px laser wire)
                double invU = 1.0 - u;
                double halo = Math.Pow(invU, 1.75);
                double softBezel = d <= 16.0 ? Math.Exp(-(d * d) / 30.0) : 0.0;
                double combinedAlpha = Math.Min(
                    1.0,
                    0.74 * halo * (0.42 + 0.58 * energy) +
                    0.30 * softBezel * (0.35 + 0.65 * energy));

                byte a = (byte)Math.Clamp((int)Math.Round(combinedAlpha * clampedScale * 255.0), 0, 255);
                if (a == 0)
                {
                    pixels[rowOffset + px] = 0;
                    continue;
                }

                // Gentle inner-bezel highlight on passing crests
                double highlightMix = softBezel * energy * 0.24;
                double cr = col.R + (255.0 - col.R) * highlightMix;
                double cg = col.G + (255.0 - col.G) * highlightMix;
                double cb = col.B + (255.0 - col.B) * highlightMix;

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

    private static void ComputeWaveAtPerimeter(
        double tPerim,
        double phase,
        int maxThickness,
        GlowPalette palette,
        double twoPi,
        out (byte R, byte G, byte B) color,
        out double localThickness,
        out double energy)
    {
        // Two smooth luminous crests gliding clockwise + gentle secondary drift
        double wave1 = 0.5 + 0.5 * Math.Sin((tPerim * 2.0 - phase * 1.45) * twoPi);
        double wave2 = 0.5 + 0.5 * Math.Sin((tPerim * 1.0 - phase * 0.72 + 0.35) * twoPi);
        double crest = wave1 * wave1;
        energy = Math.Clamp(0.24 + 0.62 * crest + 0.14 * wave2, 0.24, 1.0);
        double minT = Math.Max(22.0, maxThickness * 0.44);
        localThickness = minT + (maxThickness - minT) * energy;
        color = SampleAccentFlowColor(tPerim, phase, palette, energy);
    }

    private static void UpdateStrip(
        IntPtr hwnd,
        ref int[]? buffer,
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

            buffer = BuildStripPixels(x, y, width, height, screenW, screenH, thickness, palette, phase, masterScale, buffer);
            Marshal.Copy(buffer, 0, bits, buffer.Length);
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

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int pquns);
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
