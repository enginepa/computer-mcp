// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ComputerMcp.Gui;

public static class ScreenCapture
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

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
        string? SavedPath);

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

        NativeInput.GetCursorPos(out var cursorPt);

        using var rawBmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(rawBmp))
        {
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
                writtenPath);
        }
        finally
        {
            if (ownsScaled)
            {
                finalBmp.Dispose();
            }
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
