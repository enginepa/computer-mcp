// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ComputerMcp.Gui;

public sealed record ScreenAnnotation(
    string Shape, // "box" | "circle" | "reticle"
    int X,
    int Y,
    int Width,
    int Height,
    string? Label = null,
    string? ColorHex = null);

/// <summary>
/// Click-through, non-activating Coach Overlay for visual guidance (annotate_screen) and
/// run_steps click/drag target reticles. Strictly yields to exclusive D3D fullscreen apps
/// via SHQueryUserNotificationState so fullscreen games are never interrupted.
/// </summary>
public static class CoachOverlay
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
    private const uint WmAppDraw = 0x8000 + 10;
    private const uint WmAppClear = 0x8000 + 11;
    private const uint WmTimer = 0x0113;
    private const nuint HideTimerId = 2;

    private static readonly object StartLock = new();
    private static readonly object StateLock = new();
    private static uint _uiThreadId;
    private static bool _started;
    private static List<ScreenAnnotation> _pendingAnnotations = new();
    private static int _pendingDurationMs = 2500;

    public static bool ShowAnnotations(IReadOnlyList<ScreenAnnotation> annotations, int durationMs = 2500)
    {
        if (!ComputerMcp.Core.RuntimeSettings.Current.CoachOverlayEnabled || !OperatingSystem.IsWindows()) return false;
        if (EdgeGlowOverlay.IsExclusiveD3DFullscreen())
        {
            Clear();
            return false;
        }

        lock (StateLock)
        {
            _pendingAnnotations = annotations.Take(20).ToList();
            _pendingDurationMs = Math.Clamp(durationMs, 150, 15000);
        }

        EnsureStarted();
        uint tid = Volatile.Read(ref _uiThreadId);
        if (tid != 0)
        {
            PostThreadMessage(tid, WmAppDraw, nuint.Zero, IntPtr.Zero);
            return true;
        }
        return false;
    }

    public static void FlashReticle(int x, int y, string? label = null, int durationMs = 450)
    {
        ShowAnnotations([new ScreenAnnotation("reticle", x - 20, y - 20, 40, 40, label)], durationMs);
    }

    public static void Clear()
    {
        if (!OperatingSystem.IsWindows() || !_started) return;
        uint tid = Volatile.Read(ref _uiThreadId);
        if (tid != 0)
        {
            PostThreadMessage(tid, WmAppClear, nuint.Zero, IntPtr.Zero);
        }
    }

    private static void EnsureStarted()
    {
        if (_started) return;
        lock (StartLock)
        {
            if (_started) return;
            using var ready = new ManualResetEventSlim(false);
            var thread = new Thread(() => OverlayLoop(ready))
            {
                IsBackground = true,
                Name = "ComputerMcp.CoachOverlay",
            };
            thread.Start();
            ready.Wait(1500);
            _started = true;
        }
    }

    private static void OverlayLoop(ManualResetEventSlim ready)
    {
        PeekMessage(out _, IntPtr.Zero, 0, 0, 0);
        Volatile.Write(ref _uiThreadId, GetCurrentThreadId());

        uint exStyle = WsExLayered | WsExTransparent | WsExTopmost | WsExToolWindow | WsExNoActivate;
        IntPtr hwnd = CreateWindowEx(exStyle, "Static", string.Empty, WsPopup, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        ready.Set();

        while (GetMessage(out MSG msg, IntPtr.Zero, 0, 0) > 0)
        {
            try
            {
                if (msg.message == WmAppClear || msg.message == WmTimer)
                {
                    KillTimer(IntPtr.Zero, HideTimerId);
                    if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SwHide);
                    continue;
                }

                if (msg.message == WmAppDraw)
                {
                    if (EdgeGlowOverlay.IsExclusiveD3DFullscreen())
                    {
                        KillTimer(IntPtr.Zero, HideTimerId);
                        if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SwHide);
                        continue;
                    }

                    List<ScreenAnnotation> items;
                    int duration;
                    lock (StateLock)
                    {
                        items = new List<ScreenAnnotation>(_pendingAnnotations);
                        duration = _pendingDurationMs;
                    }

                    if (items.Count == 0 || hwnd == IntPtr.Zero)
                    {
                        if (hwnd != IntPtr.Zero) ShowWindow(hwnd, SwHide);
                        continue;
                    }

                    RenderAnnotations(hwnd, items);
                    ShowWindow(hwnd, SwShowNoActivate);
                    SetTimer(IntPtr.Zero, HideTimerId, (uint)duration, IntPtr.Zero);
                    continue;
                }

                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
            catch
            {
                // Keep overlay UI thread alive
            }
        }
    }

    private static void RenderAnnotations(IntPtr hwnd, IReadOnlyList<ScreenAnnotation> items)
    {
        var vs = System.Windows.Forms.SystemInformation.VirtualScreen;
        int w = Math.Max(1, vs.Width);
        int h = Math.Max(1, vs.Height);

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            var accent = EdgeGlowOverlay.ResolveSystemAccentColor();
            Color defaultColor = Color.FromArgb(235, accent.R, accent.G, accent.B);
            using var font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold, GraphicsUnit.Point);

            foreach (var item in items)
            {
                Color c = ParseColor(item.ColorHex, defaultColor);
                int rx = item.X - vs.X;
                int ry = item.Y - vs.Y;
                int rw = Math.Max(12, item.Width);
                int rh = Math.Max(12, item.Height);

                using var pen = new Pen(c, 3f);
                using var fill = new SolidBrush(Color.FromArgb(32, c.R, c.G, c.B));

                string shape = (item.Shape ?? "box").Trim().ToLowerInvariant();
                if (shape == "circle")
                {
                    g.FillEllipse(fill, rx, ry, rw, rh);
                    g.DrawEllipse(pen, rx, ry, rw, rh);
                }
                else if (shape == "reticle")
                {
                    int cx = rx + rw / 2;
                    int cy = ry + rh / 2;
                    int r = Math.Max(12, Math.Min(rw, rh) / 2);
                    g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
                    g.DrawLine(pen, cx - r - 6, cy, cx + r + 6, cy);
                    g.DrawLine(pen, cx, cy - r - 6, cx, cy + r + 6);
                }
                else
                {
                    g.FillRectangle(fill, rx, ry, rw, rh);
                    g.DrawRectangle(pen, rx, ry, rw, rh);
                }

                if (!string.IsNullOrWhiteSpace(item.Label))
                {
                    SizeF textSize = g.MeasureString(item.Label, font);
                    float lx = Math.Clamp(rx, 4, Math.Max(4, w - textSize.Width - 14));
                    float ly = ry >= textSize.Height + 10 ? ry - textSize.Height - 8 : ry + rh + 6;
                    using var bg = new SolidBrush(Color.FromArgb(220, 20, 24, 32));
                    using var fg = new SolidBrush(Color.White);
                    g.FillRectangle(bg, lx, ly, textSize.Width + 10, textSize.Height + 4);
                    g.DrawRectangle(pen, lx, ly, textSize.Width + 10, textSize.Height + 4);
                    g.DrawString(item.Label, font, fg, lx + 5, ly + 2);
                }
            }
        }

        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;
        try
        {
            hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
            oldBitmap = SelectObject(memDc, hBitmap);
            var ptDst = new POINT { X = vs.X, Y = vs.Y };
            var size = new SIZE { CX = w, CY = h };
            var ptSrc = new POINT { X = 0, Y = 0 };
            var blend = new BLENDFUNCTION { BlendOp = AcSrcOver, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = AcSrcAlpha };
            UpdateLayeredWindow(hwnd, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref blend, UlwAlpha);
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero) SelectObject(memDc, oldBitmap);
            if (hBitmap != IntPtr.Zero) DeleteObject(hBitmap);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    private static Color ParseColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        try
        {
            Color parsed = ColorTranslator.FromHtml(hex.Trim());
            return Color.FromArgb(235, parsed.R, parsed.G, parsed.B);
        }
        catch
        {
            return fallback;
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int CX, CY; }
    [StructLayout(LayoutKind.Sequential)] private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public nuint wParam; public IntPtr lParam; public uint time; public POINT pt; }

    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(uint exStyle, string className, string windowName, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint idThread, uint msg, nuint wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool PeekMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessage(ref MSG lpMsg);
    [DllImport("user32.dll")] private static extern nuint SetTimer(IntPtr hWnd, nuint nIDEvent, uint uElapse, IntPtr lpTimerFunc);
    [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hWnd, nuint uJurisdiction);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("user32.dll")] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
}
