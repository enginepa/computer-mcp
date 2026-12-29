// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 enginepa

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ComputerMcp.Core;
using static ComputerMcp.Gui.Win32Native;

namespace ComputerMcp.Gui;

public static class ScreenCapture
{
    private const uint PW_RENDERFULLCONTENT = 0x00000002;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

    public sealed record CaptureRegion(int X, int Y, int Width, int Height);

    public sealed record ScreenInfoItem(
        int Index,
        string DeviceName,
        bool Primary,
        int X,
        int Y,
        int Width,
        int Height);

    public sealed record CaptureResult(
        string MimeType,
        string Base64Data,
        int OriginX,
        int OriginY,
        int PhysicalWidth,
        int PhysicalHeight,
        int ImageWidth,
        int ImageHeight,
        double ScaleX,
        double ScaleY,
        int CursorX,
        int CursorY,
        string? SavedPath,
        string CaptureSource = "desktop_copy");

    public static object GetScreenInfo()
    {
        var screens = Screen.AllScreens.Select((s, idx) => new ScreenInfoItem(
            idx,
            s.DeviceName,
            s.Primary,
            s.Bounds.X,
            s.Bounds.Y,
            s.Bounds.Width,
            s.Bounds.Height)).ToList();

        NativeInput.GetCursorPos(out var pt);
        var vs = SystemInformation.VirtualScreen;

        return new
        {
            virtualScreen = new { x = vs.X, y = vs.Y, width = vs.Width, height = vs.Height },
            cursor = new { x = pt.X, y = pt.Y },
            displays = screens,
        };
    }

    internal static Rectangle ClampToBounds(Rectangle candidate, Rectangle container)
    {
        if (container.Width <= 0 || container.Height <= 0)
        {
            return new Rectangle(candidate.X, candidate.Y, Math.Max(1, candidate.Width), Math.Max(1, candidate.Height));
        }

        int left = Math.Clamp(candidate.Left, container.Left, container.Right - 1);
        int top = Math.Clamp(candidate.Top, container.Top, container.Bottom - 1);
        int right = Math.Clamp(candidate.Right, left + 1, container.Right);
        int bottom = Math.Clamp(candidate.Bottom, top + 1, container.Bottom);
        return new Rectangle(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }

    internal static Rectangle ResolveBounds(
        int? displayIndex = null,
        bool allMonitors = false,
        int? x = null,
        int? y = null,
        int? width = null,
        int? height = null,
        CaptureRegion? region = null,
        long? windowHandle = null)
    {
        if (region is not null)
        {
            if (region.Width <= 0 || region.Height <= 0)
            {
                throw new ArgumentException("region.width 与 region.height 必须大于 0");
            }

            return new Rectangle(region.X, region.Y, region.Width, region.Height);
        }

        if (x.HasValue && y.HasValue && width.HasValue && height.HasValue)
        {
            return new Rectangle(x.Value, y.Value, Math.Max(1, width.Value), Math.Max(1, height.Value));
        }

        if (windowHandle.HasValue && windowHandle.Value != 0)
        {
            IntPtr hwnd = new(windowHandle.Value);
            if (!IsWindow(hwnd))
            {
                throw new ArgumentException($"未找到窗口 hwnd=0x{windowHandle.Value:X}");
            }

            if (!GetWindowRect(hwnd, out RECT rect))
            {
                throw new ArgumentException($"无法读取窗口边界 hwnd=0x{windowHandle.Value:X}");
            }

            int w = rect.Right - rect.Left;
            int h = rect.Bottom - rect.Top;
            if (w <= 0 || h <= 0)
            {
                throw new ArgumentException($"窗口尺寸无效 hwnd=0x{windowHandle.Value:X}");
            }

            return new Rectangle(rect.Left, rect.Top, w, h);
        }

        if (allMonitors)
        {
            return SystemInformation.VirtualScreen;
        }

        var screens = Screen.AllScreens;
        Screen target = displayIndex.HasValue && displayIndex.Value >= 0 && displayIndex.Value < screens.Length
            ? screens[displayIndex.Value]
            : (Screen.PrimaryScreen ?? screens[0]);
        return target.Bounds;
    }

    public static CaptureResult Capture(
        int? displayIndex = null,
        bool allMonitors = false,
        int? x = null,
        int? y = null,
        int? width = null,
        int? height = null,
        int maxWidth = 1280,
        string format = "jpeg",
        int quality = 75,
        bool includeCursor = true,
        string? savePath = null,
        CaptureRegion? region = null,
        long? windowHandle = null)
    {
        Rectangle bounds = ResolveBounds(displayIndex, allMonitors, x, y, width, height, region, windowHandle);
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            throw new ArgumentException($"无效的截屏区域: {bounds.Width}x{bounds.Height}");
        }

        IReadOnlyList<string> privacyBlocklist = RuntimeSettings.Current.PrivacyWindowBlocklist;
        if (privacyBlocklist.Count > 0 && windowHandle.HasValue && windowHandle.Value != 0)
        {
            string winTitle = string.Empty;
            string winProc = string.Empty;
            try
            {
                winTitle = WindowTools.GetWindowTitle(windowHandle.Value);
                winProc = WindowTools.GetWindowElevationInfo(windowHandle.Value).ProcessName;
            }
            catch { }

            if (PrivacyWindowGuard.Matches(winTitle, winProc, privacyBlocklist, out string? matchedRule))
            {
                throw new SnapshotException(
                    SnapshotErrorCodes.PrivacyBlocked,
                    $"{SnapshotErrorCodes.PrivacyBlocked}: 目标窗口命中隐私屏蔽规则 '{matchedRule}'，已拒绝截屏。",
                    windowHandle,
                    winProc);
            }
        }

        NativeInput.GetCursorPos(out var cursorPt);

        string captureSource = "desktop_copy";
        using var rawBmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(rawBmp))
        {
            bool capturedOffscreen = windowHandle.HasValue
                && windowHandle.Value != 0
                && TryCaptureWindowOffscreen(new IntPtr(windowHandle.Value), bounds, g, out captureSource);

            if (!capturedOffscreen)
            {
                captureSource = "desktop_copy";
                try
                {
                    CopyFromScreenWithRetry(g, bounds);
                }
                catch (Win32Exception ex)
                {
                    throw new SnapshotException(
                        SnapshotErrorCodes.DesktopUnavailable,
                        $"{SnapshotErrorCodes.DesktopUnavailable}: 无法采集屏幕画面（可能处于锁屏或 UAC 安全桌面）: {ex.Message}",
                        windowHandle);
                }

                if (privacyBlocklist.Count > 0)
                {
                    MaskPrivacyWindows(g, bounds, privacyBlocklist);
                }
            }

            if (includeCursor && bounds.Contains(cursorPt.X, cursorPt.Y))
            {
                int cx = cursorPt.X - bounds.Left;
                int cy = cursorPt.Y - bounds.Top;
                using var penOuter = new Pen(Color.Black, 3f);
                using var penInner = new Pen(Color.Yellow, 1.8f);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawEllipse(penOuter, cx - 9, cy - 9, 18, 18);
                g.DrawEllipse(penInner, cx - 9, cy - 9, 18, 18);
                g.DrawLine(penInner, cx - 13, cy, cx + 13, cy);
                g.DrawLine(penInner, cx, cy - 13, cx, cy + 13);
            }
        }

        Bitmap finalBmp = rawBmp;
        bool ownsScaled = false;
        if (maxWidth > 0 && rawBmp.Width > maxWidth)
        {
            int targetH = Math.Max(1, (int)Math.Round(rawBmp.Height * (maxWidth / (double)rawBmp.Width)));
            finalBmp = new Bitmap(maxWidth, targetH, PixelFormat.Format32bppArgb);
            ownsScaled = true;
            using var sg = Graphics.FromImage(finalBmp);
            sg.InterpolationMode = InterpolationMode.HighQualityBicubic;
            sg.SmoothingMode = SmoothingMode.HighQuality;
            sg.DrawImage(rawBmp, 0, 0, maxWidth, targetH);
        }

        try
        {
            bool usePng = string.Equals(format, "png", StringComparison.OrdinalIgnoreCase);
            string mimeType = usePng ? "image/png" : "image/jpeg";
            using var ms = new MemoryStream();

            if (usePng)
            {
                finalBmp.Save(ms, ImageFormat.Png);
            }
            else
            {
                var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                using var encParams = new EncoderParameters(1);
                using var qualityParam = new EncoderParameter(Encoder.Quality, Math.Clamp(quality, 30, 100));
                encParams.Param[0] = qualityParam;
                finalBmp.Save(ms, codec, encParams);
            }

            byte[] bytes = ms.ToArray();
            string? writtenPath = null;
            if (!string.IsNullOrWhiteSpace(savePath))
            {
                string full = Path.GetFullPath(savePath);
                string? dir = Path.GetDirectoryName(full);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllBytes(full, bytes);
                writtenPath = full;
            }

            return new CaptureResult(
                mimeType,
                Convert.ToBase64String(bytes),
                bounds.X,
                bounds.Y,
                bounds.Width,
                bounds.Height,
                finalBmp.Width,
                finalBmp.Height,
                bounds.Width / (double)finalBmp.Width,
                bounds.Height / (double)finalBmp.Height,
                cursorPt.X,
                cursorPt.Y,
                writtenPath,
                captureSource);
        }
        finally
        {
            if (ownsScaled)
            {
                finalBmp.Dispose();
            }
        }
    }

    /// <summary>
    /// Attempts occluded per-HWND window capture via PrintWindow(PW_RENDERFULLCONTENT),
    /// validating that the captured frame is not blank/black before blitting the requested bounds.
    /// </summary>
    internal static bool TryCaptureWindowOffscreen(
        IntPtr hwnd,
        Rectangle requestedBounds,
        Graphics targetGraphics,
        out string captureSource)
    {
        captureSource = "desktop_copy";
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || IsIconic(hwnd))
        {
            return false;
        }

        if (!GetWindowRect(hwnd, out RECT winRect))
        {
            return false;
        }

        int winW = winRect.Right - winRect.Left;
        int winH = winRect.Bottom - winRect.Top;
        if (winW <= 0 || winH <= 0)
        {
            return false;
        }

        var windowBounds = new Rectangle(winRect.Left, winRect.Top, winW, winH);
        Rectangle intersection = Rectangle.Intersect(windowBounds, requestedBounds);
        if (intersection.Width <= 0 || intersection.Height <= 0)
        {
            return false;
        }

        try
        {
            using var winBmp = new Bitmap(winW, winH, PixelFormat.Format32bppArgb);
            bool ok;
            string usedSource;
            using (var wg = Graphics.FromImage(winBmp))
            {
                wg.Clear(Color.Transparent);
                IntPtr hdc = wg.GetHdc();
                try
                {
                    ok = PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT);
                    usedSource = "print_window_full_content";
                    if (!ok)
                    {
                        ok = PrintWindow(hwnd, hdc, 0);
                        usedSource = "print_window";
                    }
                }
                finally
                {
                    wg.ReleaseHdc(hdc);
                }
            }

            if (!ok || !HasNonBlankContent(winBmp))
            {
                return false;
            }

            int srcX = intersection.Left - windowBounds.Left;
            int srcY = intersection.Top - windowBounds.Top;
            int dstX = intersection.Left - requestedBounds.Left;
            int dstY = intersection.Top - requestedBounds.Top;

            // Fill background if requestedBounds extends beyond windowBounds (e.g. padded aroundElementId).
            if (intersection != requestedBounds)
            {
                targetGraphics.Clear(Color.Black);
            }

            targetGraphics.DrawImage(
                winBmp,
                new Rectangle(dstX, dstY, intersection.Width, intersection.Height),
                new Rectangle(srcX, srcY, intersection.Width, intersection.Height),
                GraphicsUnit.Pixel);

            captureSource = usedSource;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Fast O(1) 16x16 grid probe to reject completely black or transparent PrintWindow frames
    /// (e.g. DirectX/DRM/protected surfaces) so callers cleanly fall back to desktop CopyFromScreen.
    /// </summary>
    internal static bool HasNonBlankContent(Bitmap bmp)
    {
        if (bmp.Width <= 0 || bmp.Height <= 0) return false;

        int cols = Math.Min(16, bmp.Width);
        int rows = Math.Min(16, bmp.Height);
        BitmapData data = bmp.LockBits(
            new Rectangle(0, 0, bmp.Width, bmp.Height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);
        try
        {
            IntPtr scan0 = data.Scan0;
            int stride = data.Stride;
            for (int r = 0; r < rows; r++)
            {
                int y = (r * (bmp.Height - 1)) / Math.Max(1, rows - 1);
                int rowOffset = y * stride;
                for (int c = 0; c < cols; c++)
                {
                    int x = (c * (bmp.Width - 1)) / Math.Max(1, cols - 1);
                    int argb = Marshal.ReadInt32(scan0, rowOffset + x * 4);
                    if ((argb & 0x00FFFFFF) != 0)
                    {
                        return true;
                    }
                }
            }
            return false;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    internal static void CopyFromScreenWithRetry(Graphics g, Rectangle bounds)
    {
        try
        {
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
        }
        catch (Win32Exception)
        {
            // Transient invalid handle during rapid window creation / foreground transition: retry once after 50ms.
            Thread.Sleep(50);
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
        }
    }

    private static void MaskPrivacyWindows(Graphics g, Rectangle bounds, IReadOnlyList<string> blocklist)
    {
        List<WindowTools.WindowItem> windows;
        try
        {
            windows = WindowTools.ListWindows(includeEmptyTitle: true, includeMinimized: false);
        }
        catch
        {
            return;
        }

        using var maskBrush = new SolidBrush(Color.FromArgb(0xFF, 0x11, 0x18, 0x27));
        using var borderPen = new Pen(Color.FromArgb(0x99, 0x94, 0xA3, 0xB8), 1f);
        using var textBrush = new SolidBrush(Color.FromArgb(0xFF, 0xE2, 0xE8, 0xF0));
        using var font = new Font("Segoe UI", 12f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
        };

        foreach (WindowTools.WindowItem win in windows)
        {
            if (!PrivacyWindowGuard.Matches(win.Title, win.ProcessName, blocklist, out _))
                continue;

            var winRect = new Rectangle(win.X, win.Y, win.Width, win.Height);
            Rectangle hit = Rectangle.Intersect(bounds, winRect);
            if (hit.Width <= 0 || hit.Height <= 0)
                continue;

            var localRect = new Rectangle(hit.X - bounds.Left, hit.Y - bounds.Top, hit.Width, hit.Height);
            g.FillRectangle(maskBrush, localRect);
            g.DrawRectangle(
                borderPen,
                localRect.X,
                localRect.Y,
                Math.Max(0, localRect.Width - 1),
                Math.Max(0, localRect.Height - 1));
            if (localRect.Width >= 80 && localRect.Height >= 20)
            {
                g.DrawString("PRIVACY MASKED", font, textBrush, localRect, sf);
            }
        }
    }

    /// <summary>
    /// Computes a lightweight 64-bit grayscale difference hash (9x8 downsampled dHash) for L0 frame-change gating.
    /// Returns null if the region cannot be sampled (e.g. during display mode change).
    /// </summary>
    internal static ulong? TryComputeRegionDHash(Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0) return null;

        try
        {
            using var raw = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(raw))
            {
                CopyFromScreenWithRetry(g, bounds);
            }

            using var small = new Bitmap(9, 8, PixelFormat.Format32bppArgb);
            using (var sg = Graphics.FromImage(small))
            {
                sg.InterpolationMode = InterpolationMode.Bilinear;
                sg.DrawImage(raw, 0, 0, 9, 8);
            }

            ulong hash = 0;
            int bit = 0;
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    Color c1 = small.GetPixel(x, y);
                    Color c2 = small.GetPixel(x + 1, y);
                    int l1 = (c1.R * 299 + c1.G * 587 + c1.B * 114) / 1000;
                    int l2 = (c2.R * 299 + c2.G * 587 + c2.B * 114) / 1000;
                    if (l1 > l2)
                    {
                        hash |= 1UL << bit;
                    }
                    bit++;
                }
            }

            return hash;
        }
        catch
        {
            return null;
        }
    }

    internal static int HammingDistance(ulong a, ulong b) => System.Numerics.BitOperations.PopCount(a ^ b);
}
