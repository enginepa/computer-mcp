// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace ComputerMcp.Gui;

public static partial class IconMatcher
{
    public sealed record IconLibraryEntry(
        string Name,
        string Source, // "builtin" | "custom"
        int Width,
        int Height,
        string ThumbnailDataUri); // "data:image/png;base64,..."

    private const int MaxCustomIconBytes = 256 * 1024;
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly object CustomIconsLock = new();
    private static string _customIconsDirectory = Path.Combine(AppContext.BaseDirectory, "data", "icons");

    [GeneratedRegex("^[a-z0-9_-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex CustomIconNameRegex();
    public sealed record GrayImage(int Width, int Height, byte[] Pixels);

    public sealed record VisualDiffResult(
        bool Changed,
        double ChangedRatio,
        double MeanAbsDiff,
        int Width,
        int Height);

    public sealed record IconMatch(
        int X,
        int Y,
        int Width,
        int Height,
        int CenterX,
        int CenterY,
        double Score,
        double Scale);

    public sealed record IconSearchResult(
        IReadOnlyList<IconMatch> Matches,
        int OriginX,
        int OriginY,
        int SearchWidth,
        int SearchHeight,
        long ElapsedMs,
        string Source);

    public static readonly string[] BuiltInIcons =
    [
        "win_start",
        "close",
        "maximize",
        "minimize",
        "search",
        "chevron_down",
        "chevron_up",
        "menu",
    ];

    internal static GrayImage ToGrayImage(Bitmap bmp)
    {
        int w = bmp.Width;
        int h = bmp.Height;
        byte[] gray = new byte[w * h];

        var rect = new Rectangle(0, 0, w, h);
        BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            byte[] row = new byte[stride];
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(data.Scan0 + y * stride, row, 0, stride);
                int dstRow = y * w;
                for (int x = 0; x < w; x++)
                {
                    int idx = x * 4;
                    byte b = row[idx];
                    byte g = row[idx + 1];
                    byte r = row[idx + 2];
                    gray[dstRow + x] = (byte)((r * 77 + g * 150 + b * 29) >> 8);
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        return new GrayImage(w, h, gray);
    }

    internal static GrayImage ResizeGray(GrayImage src, int targetW, int targetH)
    {
        targetW = Math.Max(4, targetW);
        targetH = Math.Max(4, targetH);
        if (src.Width == targetW && src.Height == targetH) return src;

        byte[] dst = new byte[targetW * targetH];
        double scaleX = (double)src.Width / targetW;
        double scaleY = (double)src.Height / targetH;

        for (int y = 0; y < targetH; y++)
        {
            double sy = (y + 0.5) * scaleY - 0.5;
            int y0 = Math.Clamp((int)Math.Floor(sy), 0, src.Height - 1);
            int y1 = Math.Clamp(y0 + 1, 0, src.Height - 1);
            double fy = Math.Clamp(sy - y0, 0.0, 1.0);

            int row0 = y0 * src.Width;
            int row1 = y1 * src.Width;
            int dstRow = y * targetW;

            for (int x = 0; x < targetW; x++)
            {
                double sx = (x + 0.5) * scaleX - 0.5;
                int x0 = Math.Clamp((int)Math.Floor(sx), 0, src.Width - 1);
                int x1 = Math.Clamp(x0 + 1, 0, src.Width - 1);
                double fx = Math.Clamp(sx - x0, 0.0, 1.0);

                double v00 = src.Pixels[row0 + x0];
                double v10 = src.Pixels[row0 + x1];
                double v01 = src.Pixels[row1 + x0];
                double v11 = src.Pixels[row1 + x1];

                double top = v00 + (v10 - v00) * fx;
                double bot = v01 + (v11 - v01) * fx;
                dst[dstRow + x] = (byte)Math.Clamp((int)Math.Round(top + (bot - top) * fy), 0, 255);
            }
        }

        return new GrayImage(targetW, targetH, dst);
    }

    public static VisualDiffResult ComputeVisualDiff(
        GrayImage before,
        GrayImage after,
        int pixelDiffThreshold = 12,
        double changedRatioThreshold = 0.005)
    {
        if (before.Width != after.Width || before.Height != after.Height || before.Pixels.Length != after.Pixels.Length)
        {
            return new VisualDiffResult(true, 1.0, 255.0, after.Width, after.Height);
        }

        int len = before.Pixels.Length;
        if (len == 0)
        {
            return new VisualDiffResult(false, 0.0, 0.0, 0, 0);
        }

        int changedPixels = 0;
        long sumAbs = 0;
        for (int i = 0; i < len; i++)
        {
            int diff = Math.Abs(before.Pixels[i] - after.Pixels[i]);
            sumAbs += diff;
            if (diff >= pixelDiffThreshold)
            {
                changedPixels++;
            }
        }

        double ratio = (double)changedPixels / len;
        double meanAbs = (double)sumAbs / len;
        bool changed = ratio >= changedRatioThreshold || meanAbs >= 2.0;
        return new VisualDiffResult(
            changed,
            Math.Round(ratio, 4),
            Math.Round(meanAbs, 2),
            after.Width,
            after.Height);
    }

    public static GrayImage CapturePatchGrayscale(int centerX, int centerY, int radius)
    {
        int r = Math.Clamp(radius, 16, 256);
        Rectangle vs = System.Windows.Forms.SystemInformation.VirtualScreen;
        int left = Math.Clamp(centerX - r, vs.Left, Math.Max(vs.Left, vs.Right - 1));
        int top = Math.Clamp(centerY - r, vs.Top, Math.Max(vs.Top, vs.Bottom - 1));
        int right = Math.Clamp(centerX + r, left + 1, vs.Right);
        int bottom = Math.Clamp(centerY + r, top + 1, vs.Bottom);
        int w = Math.Max(1, right - left);
        int h = Math.Max(1, bottom - top);

        using var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.CopyFromScreen(left, top, 0, 0, new Size(w, h), CopyPixelOperation.SourceCopy);
        }

        return ToGrayImage(bmp);
    }

    public static void SetCustomIconsDirectory(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            throw new ArgumentException("自定义图标目录路径不能为空", nameof(directoryPath));
        }

        string full = Path.GetFullPath(directoryPath);
        lock (CustomIconsLock)
        {
            _customIconsDirectory = full;
        }
    }

    public static string GetCustomIconsDirectory()
    {
        lock (CustomIconsLock)
        {
            return _customIconsDirectory;
        }
    }

    private static string ValidateCustomIconName(string? name)
    {
        if (string.IsNullOrEmpty(name) || !CustomIconNameRegex().IsMatch(name))
        {
            throw new ArgumentException(
                $"无效图标名称 '{name}'，必须匹配 ^[a-z0-9_-]{{1,64}}$",
                nameof(name));
        }

        return name;
    }

    private static string ResolveCustomIconPath(string directory, string name)
    {
        string baseDir = Path.GetFullPath(directory);
        string candidate = Path.GetFullPath(Path.Combine(baseDir, $"{name}.png"));
        string prefix = baseDir.EndsWith(Path.DirectorySeparatorChar)
            ? baseDir
            : baseDir + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"无效图标路径 '{name}'", nameof(name));
        }

        return candidate;
    }

    private static bool HasPngSignature(byte[] bytes)
    {
        if (bytes.Length < PngSignature.Length) return false;
        for (int i = 0; i < PngSignature.Length; i++)
        {
            if (bytes[i] != PngSignature[i]) return false;
        }

        return true;
    }

    private static string ToPngDataUri(byte[] pngBytes) =>
        $"data:image/png;base64,{Convert.ToBase64String(pngBytes)}";

    private static string GrayToPngDataUri(GrayImage gray)
    {
        using var bmp = new Bitmap(gray.Width, gray.Height, PixelFormat.Format32bppArgb);
        var rect = new Rectangle(0, 0, gray.Width, gray.Height);
        BitmapData data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = data.Stride;
            byte[] row = new byte[stride];
            for (int y = 0; y < gray.Height; y++)
            {
                int srcRow = y * gray.Width;
                for (int x = 0; x < gray.Width; x++)
                {
                    byte v = gray.Pixels[srcRow + x];
                    int idx = x * 4;
                    row[idx] = v;
                    row[idx + 1] = v;
                    row[idx + 2] = v;
                    row[idx + 3] = 255;
                }
                Marshal.Copy(row, 0, data.Scan0 + y * stride, stride);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }

        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ToPngDataUri(ms.ToArray());
    }

    public static IReadOnlyList<IconLibraryEntry> ListIcons()
    {
        var entries = new List<IconLibraryEntry>(BuiltInIcons.Length);
        foreach (string name in BuiltInIcons)
        {
            GrayImage tpl = CreateBuiltInTemplate(name);
            entries.Add(new IconLibraryEntry(
                name,
                "builtin",
                tpl.Width,
                tpl.Height,
                GrayToPngDataUri(tpl)));
        }

        string dir;
        lock (CustomIconsLock)
        {
            dir = _customIconsDirectory;
        }

        if (Directory.Exists(dir))
        {
            var customEntries = new List<IconLibraryEntry>();
            foreach (string filePath in Directory.EnumerateFiles(dir, "*.png"))
            {
                string fileName = Path.GetFileNameWithoutExtension(filePath);
                if (!CustomIconNameRegex().IsMatch(fileName)) continue;
                if (BuiltInIcons.Contains(fileName, StringComparer.Ordinal)) continue;

                try
                {
                    var fi = new FileInfo(filePath);
                    if (fi.Length <= 0 || fi.Length > MaxCustomIconBytes) continue;
                    byte[] bytes = File.ReadAllBytes(filePath);
                    if (!HasPngSignature(bytes)) continue;

                    using var ms = new MemoryStream(bytes, writable: false);
                    using var bmp = new Bitmap(ms);
                    if (bmp.RawFormat.Guid != ImageFormat.Png.Guid || bmp.Width <= 0 || bmp.Height <= 0)
                    {
                        continue;
                    }

                    customEntries.Add(new IconLibraryEntry(
                        fileName,
                        "custom",
                        bmp.Width,
                        bmp.Height,
                        ToPngDataUri(bytes)));
                }
                catch
                {
                    // Skip unreadable/corrupted icon files in the custom directory.
                }
            }

            customEntries.Sort((a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
            entries.AddRange(customEntries);
        }

        return entries;
    }

    public static IconLibraryEntry SaveCustomIcon(string name, byte[] pngBytes)
    {
        string validName = ValidateCustomIconName(name);
        if (BuiltInIcons.Contains(validName, StringComparer.Ordinal))
        {
            throw new ArgumentException($"不能覆盖内置图标 '{validName}'", nameof(name));
        }

        if (pngBytes is null || pngBytes.Length == 0)
        {
            throw new ArgumentException("PNG 图像数据不能为空", nameof(pngBytes));
        }

        if (pngBytes.Length > MaxCustomIconBytes)
        {
            throw new ArgumentException($"PNG 图像超过大小限制 ({MaxCustomIconBytes} 字节)", nameof(pngBytes));
        }

        if (!HasPngSignature(pngBytes))
        {
            throw new ArgumentException("无效的 PNG 文件头", nameof(pngBytes));
        }

        int width;
        int height;
        try
        {
            using var ms = new MemoryStream(pngBytes, writable: false);
            using var bmp = new Bitmap(ms);
            if (bmp.RawFormat.Guid != ImageFormat.Png.Guid)
            {
                throw new ArgumentException("图像格式不是有效的 PNG", nameof(pngBytes));
            }
            width = bmp.Width;
            height = bmp.Height;
            if (width <= 0 || height <= 0)
            {
                throw new ArgumentException("PNG 图像尺寸无效", nameof(pngBytes));
            }
        }
        catch (ArgumentException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new ArgumentException($"无法解码 PNG 图像: {ex.Message}", nameof(pngBytes), ex);
        }

        lock (CustomIconsLock)
        {
            Directory.CreateDirectory(_customIconsDirectory);
            string targetPath = ResolveCustomIconPath(_customIconsDirectory, validName);
            string tempPath = targetPath + $".{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllBytes(tempPath, pngBytes);
                File.Move(tempPath, targetPath, overwrite: true);
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }
        }

        return new IconLibraryEntry(validName, "custom", width, height, ToPngDataUri(pngBytes));
    }

    public static bool DeleteCustomIcon(string name)
    {
        string validName = ValidateCustomIconName(name);
        if (BuiltInIcons.Contains(validName, StringComparer.Ordinal))
        {
            return false;
        }

        lock (CustomIconsLock)
        {
            string targetPath = ResolveCustomIconPath(_customIconsDirectory, validName);
            if (!File.Exists(targetPath))
            {
                return false;
            }

            File.Delete(targetPath);
            return true;
        }
    }

    private static bool TryLoadCustomIcon(string iconName, out GrayImage? template)
    {
        template = null;
        if (!CustomIconNameRegex().IsMatch(iconName))
        {
            return false;
        }

        string targetPath;
        lock (CustomIconsLock)
        {
            targetPath = ResolveCustomIconPath(_customIconsDirectory, iconName);
            if (!File.Exists(targetPath))
            {
                return false;
            }

            try
            {
                byte[] bytes = File.ReadAllBytes(targetPath);
                if (bytes.Length == 0 || bytes.Length > MaxCustomIconBytes || !HasPngSignature(bytes))
                {
                    return false;
                }

                using var ms = new MemoryStream(bytes, writable: false);
                using var bmp = new Bitmap(ms);
                if (bmp.Width <= 0 || bmp.Height <= 0)
                {
                    return false;
                }

                template = ToGrayImage(bmp);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    internal static GrayImage CreateThinCloseTemplate()
    {
        const int size = 24;
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.White, 1.15f)
            {
                StartCap = LineCap.Flat,
                EndCap = LineCap.Flat,
            };
            g.DrawLine(pen, 6, 6, 18, 18);
            g.DrawLine(pen, 18, 6, 6, 18);
        }

        return ToGrayImage(bmp);
    }

    internal static GrayImage CreateBuiltInTemplate(string iconName)
    {
        string key = (iconName ?? string.Empty).Trim().ToLowerInvariant();
        if (!BuiltInIcons.Contains(key))
        {
            throw new ArgumentException($"未知内置图标 '{iconName}'，可选: {string.Join(", ", BuiltInIcons)}");
        }

        const int size = 24;
        using var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.White, 2.2f)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round,
            };
            using var brush = new SolidBrush(Color.White);

            switch (key)
            {
                case "win_start":
                    // Windows 11 2x2 tile logo
                    g.SmoothingMode = SmoothingMode.None;
                    g.FillRectangle(brush, 3, 3, 8, 8);
                    g.FillRectangle(brush, 13, 3, 8, 8);
                    g.FillRectangle(brush, 3, 13, 8, 8);
                    g.FillRectangle(brush, 13, 13, 8, 8);
                    break;

                case "close":
                    g.DrawLine(pen, 5, 5, 19, 19);
                    g.DrawLine(pen, 19, 5, 5, 19);
                    break;

                case "maximize":
                    g.SmoothingMode = SmoothingMode.None;
                    using (var thinPen = new Pen(Color.White, 2f))
                    {
                        g.DrawRectangle(thinPen, 5, 5, 14, 14);
                    }
                    break;

                case "minimize":
                    g.SmoothingMode = SmoothingMode.None;
                    g.FillRectangle(brush, 4, 11, 16, 2);
                    break;

                case "search":
                    g.DrawEllipse(pen, 4, 4, 11, 11);
                    g.DrawLine(pen, 13.5f, 13.5f, 20, 20);
                    break;

                case "chevron_down":
                    g.DrawLines(pen, [new PointF(5, 8), new PointF(12, 16), new PointF(19, 8)]);
                    break;

                case "chevron_up":
                    g.DrawLines(pen, [new PointF(5, 16), new PointF(12, 8), new PointF(19, 16)]);
                    break;

                case "menu":
                    g.SmoothingMode = SmoothingMode.None;
                    g.FillRectangle(brush, 4, 5, 16, 2);
                    g.FillRectangle(brush, 4, 11, 16, 2);
                    g.FillRectangle(brush, 4, 17, 16, 2);
                    break;
            }
        }

        return ToGrayImage(bmp);
    }

    internal static IReadOnlyList<IconMatch> MatchTemplateInGray(
        GrayImage haystack,
        GrayImage template,
        int originX = 0,
        int originY = 0,
        double threshold = 0.68,
        int maxResults = 5,
        IReadOnlyList<double>? scales = null,
        bool allowInverted = true)
    {
        double clampedThreshold = Math.Clamp(threshold, 0.30, 0.99);
        int limit = Math.Clamp(maxResults, 1, 20);
        IReadOnlyList<double> scaleList = scales is { Count: > 0 } ? scales : [0.8, 1.0, 1.25];

        var candidates = new List<IconMatch>();

        // Precompute summed-area tables (integral sum & sum-of-squares) once per haystack so
        // flat/uniform patches are rejected in O(1) before touching the template inner loop.
        var (integralSum, integralSumSq) = BuildIntegralTables(haystack);

        foreach (double rawScale in scaleList)
        {
            double scale = Math.Clamp(rawScale, 0.4, 2.5);
            int tw = Math.Max(6, (int)Math.Round(template.Width * scale));
            int th = Math.Max(6, (int)Math.Round(template.Height * scale));
            if (tw > haystack.Width || th > haystack.Height) continue;

            GrayImage scaledTpl = ResizeGray(template, tw, th);
            int tplLen = tw * th;

            double tplMean = 0;
            for (int i = 0; i < tplLen; i++) tplMean += scaledTpl.Pixels[i];
            tplMean /= tplLen;

            double[] tplZero = new double[tplLen];
            double tplNormSq = 0;
            for (int i = 0; i < tplLen; i++)
            {
                double v = scaledTpl.Pixels[i] - tplMean;
                tplZero[i] = v;
                tplNormSq += v * v;
            }
            if (tplNormSq < 1e-6) continue;
            double tplNorm = Math.Sqrt(tplNormSq);

            // Coarse stride for fast scan, then refine around local peaks
            int stride = (haystack.Width * haystack.Height > 400_000) ? 2 : 1;
            int maxX = haystack.Width - tw;
            int maxY = haystack.Height - th;
            double coarseThreshold = clampedThreshold - (stride > 1 ? 0.08 : 0.0);

            var coarseHits = new List<(int x, int y, double score)>();
            int rowCount = (maxY / stride) + 1;
            object hitsLock = new();

            Parallel.For(
                0,
                rowCount,
                () => new List<(int x, int y, double score)>(),
                (rowIdx, _, localHits) =>
                {
                    int y = rowIdx * stride;
                    for (int x = 0; x <= maxX; x += stride)
                    {
                        double score = ComputeNcc(haystack, integralSum, integralSumSq, x, y, tw, th, tplZero, tplNorm, allowInverted);
                        if (score >= coarseThreshold)
                        {
                            localHits.Add((x, y, score));
                        }
                    }
                    return localHits;
                },
                localHits =>
                {
                    if (localHits.Count > 0)
                    {
                        lock (hitsLock)
                        {
                            coarseHits.AddRange(localHits);
                        }
                    }
                });

            if (stride > 1 && coarseHits.Count > 0)
            {
                var visited = new HashSet<long>();
                foreach (var (cx, cy, _) in coarseHits)
                {
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ny = cy + dy;
                        if (ny < 0 || ny > maxY) continue;
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = cx + dx;
                            if (nx < 0 || nx > maxX) continue;
                            long pack = ((long)ny << 32) | (uint)nx;
                            if (!visited.Add(pack)) continue;

                            double refined = ComputeNcc(haystack, integralSum, integralSumSq, nx, ny, tw, th, tplZero, tplNorm, allowInverted);
                            if (refined >= clampedThreshold)
                            {
                                candidates.Add(new IconMatch(
                                    originX + nx,
                                    originY + ny,
                                    tw,
                                    th,
                                    originX + nx + tw / 2,
                                    originY + ny + th / 2,
                                    Math.Round(refined, 4),
                                    Math.Round(scale, 3)));
                            }
                        }
                    }
                }
            }
            else
            {
                foreach (var (hx, hy, score) in coarseHits)
                {
                    if (score >= clampedThreshold)
                    {
                        candidates.Add(new IconMatch(
                            originX + hx,
                            originY + hy,
                            tw,
                            th,
                            originX + hx + tw / 2,
                            originY + hy + th / 2,
                            Math.Round(score, 4),
                            Math.Round(scale, 3)));
                    }
                }
            }
        }

        // Non-maximum suppression (IoU > 0.35 suppresses lower-scoring overlapping boxes)
        candidates.Sort((a, b) => b.Score.CompareTo(a.Score));
        var selected = new List<IconMatch>(limit);
        foreach (var cand in candidates)
        {
            if (selected.Count >= limit) break;
            bool overlaps = false;
            foreach (var kept in selected)
            {
                if (ComputeIoU(cand, kept) > 0.35)
                {
                    overlaps = true;
                    break;
                }
            }
            if (!overlaps)
            {
                selected.Add(cand);
            }
        }

        return selected;
    }

    private static (long[] Sum, long[] SumSq) BuildIntegralTables(GrayImage img)
    {
        int w = img.Width;
        int h = img.Height;
        int stride = w + 1;
        var sum = new long[(h + 1) * stride];
        var sumSq = new long[(h + 1) * stride];
        byte[] pixels = img.Pixels;

        for (int y = 0; y < h; y++)
        {
            long rowSum = 0;
            long rowSumSq = 0;
            int srcRow = y * w;
            int dstRow = (y + 1) * stride;
            int prevRow = y * stride;
            for (int x = 0; x < w; x++)
            {
                long v = pixels[srcRow + x];
                rowSum += v;
                rowSumSq += v * v;
                sum[dstRow + x + 1] = sum[prevRow + x + 1] + rowSum;
                sumSq[dstRow + x + 1] = sumSq[prevRow + x + 1] + rowSumSq;
            }
        }

        return (sum, sumSq);
    }

    private static double ComputeNcc(
        GrayImage haystack,
        long[] integralSum,
        long[] integralSumSq,
        int x,
        int y,
        int tw,
        int th,
        double[] tplZero,
        double tplNorm,
        bool allowInverted)
    {
        int hw = haystack.Width;
        int istride = hw + 1;
        int n = tw * th;

        int r1 = y * istride;
        int r2 = (y + th) * istride;
        int c1 = x;
        int c2 = x + tw;

        long sum = integralSum[r2 + c2] - integralSum[r1 + c2] - integralSum[r2 + c1] + integralSum[r1 + c1];
        long sumSq = integralSumSq[r2 + c2] - integralSumSq[r1 + c2] - integralSumSq[r2 + c1] + integralSumSq[r1 + c1];
        double patchNormSq = sumSq - ((double)sum * sum) / n;

        // O(1) rejection of flat/solid-color patches before entering the inner pixel loop
        if (patchNormSq < n * 16.0) return 0.0;

        byte[] hp = haystack.Pixels;
        double dot = 0;
        int ti = 0;
        for (int ty = 0; ty < th; ty++)
        {
            int row = (y + ty) * hw + x;
            for (int tx = 0; tx < tw; tx++)
            {
                // Since sum(tplZero) == 0, sum((hp - mean) * tplZero) == sum(hp * tplZero)
                dot += hp[row + tx] * tplZero[ti++];
            }
        }

        double ncc = dot / (Math.Sqrt(patchNormSq) * tplNorm);
        return allowInverted ? Math.Abs(ncc) : ncc;
    }

    private static double ComputeIoU(IconMatch a, IconMatch b)
    {
        int x1 = Math.Max(a.X, b.X);
        int y1 = Math.Max(a.Y, b.Y);
        int x2 = Math.Min(a.X + a.Width, b.X + b.Width);
        int y2 = Math.Min(a.Y + a.Height, b.Y + b.Height);
        int interW = Math.Max(0, x2 - x1);
        int interH = Math.Max(0, y2 - y1);
        double inter = (double)interW * interH;
        if (inter <= 0) return 0.0;
        double union = (double)a.Width * a.Height + (double)b.Width * b.Height - inter;
        return union > 0 ? inter / union : 0.0;
    }

    public static IconSearchResult FindIcon(
        string? iconName = null,
        string? templatePath = null,
        int? displayIndex = null,
        ScreenCapture.CaptureRegion? region = null,
        long? windowHandle = null,
        double threshold = 0.68,
        int maxResults = 5,
        IReadOnlyList<double>? scales = null,
        bool? allowInverted = null)
    {
        var sw = Stopwatch.StartNew();

        GrayImage template;
        GrayImage? secondaryTemplate = null;
        IReadOnlyList<double>? effectiveScales = scales;
        string source;
        bool useInverted;

        if (!string.IsNullOrWhiteSpace(templatePath))
        {
            string full = Path.GetFullPath(templatePath);
            if (!File.Exists(full))
            {
                throw new FileNotFoundException($"未找到模板图像文件: {full}");
            }
            using var tplBmp = new Bitmap(full);
            template = ToGrayImage(tplBmp);
            source = $"file:{Path.GetFileName(full)}";
            useInverted = allowInverted ?? false;
        }
        else if (!string.IsNullOrWhiteSpace(iconName))
        {
            string key = iconName.Trim().ToLowerInvariant();
            if (TryLoadCustomIcon(key, out GrayImage? customTemplate) && customTemplate is not null)
            {
                template = customTemplate;
                source = $"custom:{key}";
                useInverted = allowInverted ?? false;
            }
            else
            {
                template = CreateBuiltInTemplate(key);
                source = $"builtin:{key}";
                useInverted = allowInverted ?? true;
                if (key == "close")
                {
                    secondaryTemplate = CreateThinCloseTemplate();
                    if (effectiveScales is not { Count: > 0 })
                    {
                        effectiveScales = [0.65, 0.8, 1.0, 1.25, 1.5];
                    }
                }
            }
        }
        else
        {
            throw new ArgumentException("必须提供 iconName 或 templatePath 之一");
        }

        Rectangle bounds = ScreenCapture.ResolveBounds(
            displayIndex: displayIndex,
            region: region,
            windowHandle: windowHandle);

        GrayImage haystack;
        using (var screenBmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(screenBmp))
            {
                bool capturedOffscreen = windowHandle.HasValue
                    && windowHandle.Value != 0
                    && ScreenCapture.TryCaptureWindowOffscreen(
                        new IntPtr(windowHandle.Value),
                        bounds,
                        g,
                        out _);

                if (!capturedOffscreen)
                {
                    try
                    {
                        ScreenCapture.CopyFromScreenWithRetry(g, bounds);
                    }
                    catch (System.ComponentModel.Win32Exception ex)
                    {
                        throw new SnapshotException(
                            SnapshotErrorCodes.DesktopUnavailable,
                            $"{SnapshotErrorCodes.DesktopUnavailable}: 无法采集屏幕画面: {ex.Message}",
                            windowHandle);
                    }
                }
            }
            haystack = ToGrayImage(screenBmp);
        }

        var matches = MatchTemplateInGray(
            haystack,
            template,
            bounds.X,
            bounds.Y,
            threshold,
            maxResults,
            effectiveScales,
            useInverted);

        if (secondaryTemplate is not null)
        {
            var thinMatches = MatchTemplateInGray(
                haystack,
                secondaryTemplate,
                bounds.X,
                bounds.Y,
                threshold,
                maxResults,
                effectiveScales,
                useInverted);

            if (thinMatches.Count > 0)
            {
                matches = MergeMatchesWithNms(matches, thinMatches, Math.Clamp(maxResults, 1, 20));
            }
        }

        sw.Stop();
        return new IconSearchResult(
            matches,
            bounds.X,
            bounds.Y,
            bounds.Width,
            bounds.Height,
            sw.ElapsedMilliseconds,
            source);
    }

    internal static IReadOnlyList<IconMatch> MergeMatchesWithNms(
        IReadOnlyList<IconMatch> primary,
        IReadOnlyList<IconMatch> secondary,
        int limit)
    {
        var combined = new List<IconMatch>(primary.Count + secondary.Count);
        combined.AddRange(primary);
        combined.AddRange(secondary);
        combined.Sort((a, b) => b.Score.CompareTo(a.Score));

        var selected = new List<IconMatch>(Math.Min(limit, combined.Count));
        foreach (var cand in combined)
        {
            if (selected.Count >= limit) break;
            bool overlaps = false;
            foreach (var kept in selected)
            {
                if (ComputeIoU(cand, kept) > 0.35)
                {
                    overlaps = true;
                    break;
                }
            }
            if (!overlaps)
            {
                selected.Add(cand);
            }
        }

        return selected;
    }
}
