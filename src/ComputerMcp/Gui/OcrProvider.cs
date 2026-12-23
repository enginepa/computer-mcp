// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace ComputerMcp.Gui;

public sealed record OcrTextItem(string Text, int X, int Y, int Width, int Height)
{
    public int CenterX => X + Width / 2;
    public int CenterY => Y + Height / 2;
}

public sealed record OcrRecognitionResult(string Status, IReadOnlyList<OcrTextItem> Items);

internal interface IOcrProvider
{
    OcrRecognitionResult Recognize(Rectangle screenBounds);
    OcrRecognitionResult Recognize(Rectangle screenBounds, nint windowHandle) => Recognize(screenBounds);
}

/// <summary>
/// Thin WinRT <see cref="OcrEngine"/> wrapper that recognizes text from an in-memory screen region,
/// merges adjacent words within each OCR line, and removes OCR items already represented by UIAutomation elements.
/// </summary>
public sealed class OcrProvider : IOcrProvider
{
    public const string StatusOk = "ok";
    public const string StatusUnavailableNoLanguagePack = "unavailable_no_language_pack";
    public const string StatusOff = "off";
    public const string StatusSkipped = "skipped";
    public const string StatusFailed = "failed";

    public OcrRecognitionResult Recognize(Rectangle screenBounds) => Recognize(screenBounds, 0);

    public OcrRecognitionResult Recognize(Rectangle screenBounds, nint windowHandle)
    {
        if (screenBounds.Width <= 0 || screenBounds.Height <= 0)
        {
            return new OcrRecognitionResult(StatusOk, Array.Empty<OcrTextItem>());
        }

        OcrEngine? engine;
        try
        {
            engine = OcrEngine.TryCreateFromUserProfileLanguages();
        }
        catch
        {
            return new OcrRecognitionResult(StatusUnavailableNoLanguagePack, Array.Empty<OcrTextItem>());
        }

        if (engine is null)
        {
            return new OcrRecognitionResult(StatusUnavailableNoLanguagePack, Array.Empty<OcrTextItem>());
        }

        try
        {
            using Bitmap rawBitmap = CaptureRegion(screenBounds, windowHandle, out int originX, out int originY);
            double avgLuminance = ComputeAverageLuminance(rawBitmap);
            Bitmap? invertedBitmap = avgLuminance < 105.0 ? InvertBitmap(rawBitmap) : null;
            try
            {
                Bitmap working = invertedBitmap ?? rawBitmap;
                double upscale = ComputeUpscaleFactor(working.Width, working.Height);
                Bitmap? scaledBitmap = upscale > 1.0 ? UpscaleBitmap(working, upscale) : null;
                try
                {
                    Bitmap ocrTarget = scaledBitmap ?? working;
                    using SoftwareBitmap softwareBitmap = ToSoftwareBitmap(ocrTarget);
                    IReadOnlyList<OcrTextItem> primaryItems = RecognizeSoftwareBitmap(engine, softwareBitmap, originX, originY, upscale);

                    if (upscale > 1.0)
                    {
                        OcrEngine? enEngine = TryCreateEnglishComplementEngine(engine);
                        if (enEngine is not null)
                        {
                            IReadOnlyList<OcrTextItem> enItems = RecognizeSoftwareBitmap(enEngine, softwareBitmap, originX, originY, upscale);
                            primaryItems = MergeDualLanguageItems(primaryItems, enItems);
                        }
                    }

                    return new OcrRecognitionResult(StatusOk, primaryItems);
                }
                finally
                {
                    scaledBitmap?.Dispose();
                }
            }
            finally
            {
                invertedBitmap?.Dispose();
            }
        }
        catch (Win32Exception)
        {
            // Locked screen / UAC secure desktop rejection must surface as ERR_DESKTOP_UNAVAILABLE.
            throw;
        }
        catch
        {
            return new OcrRecognitionResult(StatusFailed, Array.Empty<OcrTextItem>());
        }
    }

    internal static double ComputeUpscaleFactor(int width, int height)
    {
        if (width <= 0 || height <= 0) return 1.0;
        // 3x upscale on compact crops (e.g. terminal/status strips) and 2x on medium panels (<= 1280x720)
        // to sharpen small monospace glyphs while staying safely below WinRT OcrEngine.MaxImageDimension.
        if (width <= 640 && height <= 320 && Math.Max(width, height) * 3 <= 2400)
        {
            return 3.0;
        }

        if (width <= 1280 && height <= 720 && Math.Max(width, height) * 2 <= 2800)
        {
            return 2.0;
        }

        return 1.0;
    }

    internal static double ComputeAverageLuminance(Bitmap bitmap)
    {
        if (bitmap.Width <= 0 || bitmap.Height <= 0) return 255.0;

        Rectangle rect = new(0, 0, bitmap.Width, bitmap.Height);
        BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = Math.Abs(data.Stride);
            byte[] pixels = new byte[stride * bitmap.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);

            int stepX = Math.Max(1, bitmap.Width / 64);
            int stepY = Math.Max(1, bitmap.Height / 64);
            double sum = 0;
            long count = 0;

            for (int y = 0; y < bitmap.Height; y += stepY)
            {
                int rowOffset = y * stride;
                for (int x = 0; x < bitmap.Width; x += stepX)
                {
                    int idx = rowOffset + x * 4;
                    byte b = pixels[idx];
                    byte g = pixels[idx + 1];
                    byte r = pixels[idx + 2];
                    sum += 0.299 * r + 0.587 * g + 0.114 * b;
                    count++;
                }
            }

            return count > 0 ? sum / count : 255.0;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    internal static Bitmap InvertBitmap(Bitmap source)
    {
        var inverted = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
        Rectangle rect = new(0, 0, source.Width, source.Height);
        BitmapData srcData = source.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        BitmapData dstData = inverted.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            int stride = Math.Abs(srcData.Stride);
            byte[] pixels = new byte[stride * source.Height];
            Marshal.Copy(srcData.Scan0, pixels, 0, pixels.Length);

            for (int y = 0; y < source.Height; y++)
            {
                int rowOffset = y * stride;
                for (int x = 0; x < source.Width; x++)
                {
                    int idx = rowOffset + x * 4;
                    pixels[idx] = (byte)(255 - pixels[idx]);         // B
                    pixels[idx + 1] = (byte)(255 - pixels[idx + 1]); // G
                    pixels[idx + 2] = (byte)(255 - pixels[idx + 2]); // R
                    pixels[idx + 3] = 255;                           // A
                }
            }

            Marshal.Copy(pixels, 0, dstData.Scan0, pixels.Length);
            return inverted;
        }
        catch
        {
            inverted.Dispose();
            throw;
        }
        finally
        {
            source.UnlockBits(srcData);
            inverted.UnlockBits(dstData);
        }
    }

    private static OcrEngine? TryCreateEnglishComplementEngine(OcrEngine primary)
    {
        try
        {
            string primaryTag = primary.RecognizerLanguage?.LanguageTag ?? string.Empty;
            if (primaryTag.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var enLang = new Language("en-US");
            if (!OcrEngine.IsLanguageSupported(enLang))
            {
                return null;
            }

            return OcrEngine.TryCreateFromLanguage(enLang);
        }
        catch
        {
            return null;
        }
    }

    internal static IReadOnlyList<OcrTextItem> MergeDualLanguageItems(
        IReadOnlyList<OcrTextItem> primaryItems,
        IReadOnlyList<OcrTextItem> englishItems)
    {
        if (englishItems.Count == 0) return primaryItems;
        if (primaryItems.Count == 0) return englishItems;

        var result = new List<OcrTextItem>(primaryItems);
        var replacedPrimaryIndices = new HashSet<int>();
        var additions = new List<OcrTextItem>();

        foreach (OcrTextItem en in englishItems)
        {
            if (!IsAsciiDominant(en.Text)) continue;

            var overlappingIndices = new List<int>();
            bool overlapsCjkPrimary = false;
            for (int i = 0; i < result.Count; i++)
            {
                OcrTextItem pri = result[i];
                if (!ItemsOverlap(pri, en)) continue;

                if (ContainsCjk(pri.Text))
                {
                    overlapsCjkPrimary = true;
                    break;
                }

                overlappingIndices.Add(i);
            }

            if (overlapsCjkPrimary) continue;

            if (overlappingIndices.Count > 0)
            {
                foreach (int idx in overlappingIndices)
                {
                    replacedPrimaryIndices.Add(idx);
                }

                additions.Add(en);
            }
            else
            {
                additions.Add(en);
            }
        }

        if (replacedPrimaryIndices.Count == 0 && additions.Count == 0)
        {
            return primaryItems;
        }

        var merged = new List<OcrTextItem>(result.Count - replacedPrimaryIndices.Count + additions.Count);
        for (int i = 0; i < result.Count; i++)
        {
            if (!replacedPrimaryIndices.Contains(i))
            {
                merged.Add(result[i]);
            }
        }

        merged.AddRange(additions);
        return merged
            .OrderBy(i => i.CenterY)
            .ThenBy(i => i.CenterX)
            .ToList();
    }

    private static bool ContainsCjk(string text)
    {
        foreach (char ch in text)
        {
            if (IsCjkOrFullWidth(ch)) return true;
        }

        return false;
    }

    private static bool IsAsciiDominant(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        int total = 0;
        int asciiTech = 0;
        foreach (char ch in text)
        {
            if (char.IsWhiteSpace(ch)) continue;
            total++;
            if (ch >= 0x21 && ch <= 0x7E) asciiTech++;
        }

        return total >= 2 && asciiTech * 10 >= total * 8;
    }

    private static bool ItemsOverlap(OcrTextItem a, OcrTextItem b)
    {
        int interLeft = Math.Max(a.X, b.X);
        int interTop = Math.Max(a.Y, b.Y);
        int interRight = Math.Min(a.X + a.Width, b.X + b.Width);
        int interBottom = Math.Min(a.Y + a.Height, b.Y + b.Height);
        if (interRight <= interLeft || interBottom <= interTop) return false;

        long interArea = (long)(interRight - interLeft) * (interBottom - interTop);
        long minArea = Math.Min((long)Math.Max(1, a.Width) * Math.Max(1, a.Height), (long)Math.Max(1, b.Width) * Math.Max(1, b.Height));
        return interArea * 10 >= minArea * 3;
    }

    private static Bitmap UpscaleBitmap(Bitmap source, double scale)
    {
        int targetW = Math.Max(1, (int)Math.Round(source.Width * scale));
        int targetH = Math.Max(1, (int)Math.Round(source.Height * scale));
        var scaled = new Bitmap(targetW, targetH, PixelFormat.Format32bppArgb);
        try
        {
            using Graphics g = Graphics.FromImage(scaled);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(source, 0, 0, targetW, targetH);
            return scaled;
        }
        catch
        {
            scaled.Dispose();
            throw;
        }
    }

    internal static Rectangle ClampCropBounds(
        Rectangle requestedScreenBounds,
        int windowOriginX,
        int windowOriginY,
        int windowWidth,
        int windowHeight)
    {
        if (requestedScreenBounds.Width <= 0 ||
            requestedScreenBounds.Height <= 0 ||
            windowWidth <= 0 ||
            windowHeight <= 0)
        {
            return Rectangle.Empty;
        }

        int relLeft = requestedScreenBounds.Left - windowOriginX;
        int relTop = requestedScreenBounds.Top - windowOriginY;
        int relRight = requestedScreenBounds.Right - windowOriginX;
        int relBottom = requestedScreenBounds.Bottom - windowOriginY;

        int clampedLeft = Math.Clamp(relLeft, 0, windowWidth);
        int clampedTop = Math.Clamp(relTop, 0, windowHeight);
        int clampedRight = Math.Clamp(relRight, 0, windowWidth);
        int clampedBottom = Math.Clamp(relBottom, 0, windowHeight);

        int width = clampedRight - clampedLeft;
        int height = clampedBottom - clampedTop;
        return width > 0 && height > 0
            ? new Rectangle(clampedLeft, clampedTop, width, height)
            : Rectangle.Empty;
    }

    private static Bitmap CaptureRegion(Rectangle bounds, nint windowHandle, out int originX, out int originY)
    {
        originX = bounds.X;
        originY = bounds.Y;

        if (windowHandle != 0 && Win32Native.GetWindowRect(windowHandle, out Win32Native.RECT winRect))
        {
            int winW = winRect.Right - winRect.Left;
            int winH = winRect.Bottom - winRect.Top;
            Rectangle relativeCrop = ClampCropBounds(bounds, winRect.Left, winRect.Top, winW, winH);
            if (relativeCrop.Width > 0 && relativeCrop.Height > 0)
            {
                var clampedScreenBounds = new Rectangle(
                    winRect.Left + relativeCrop.X,
                    winRect.Top + relativeCrop.Y,
                    relativeCrop.Width,
                    relativeCrop.Height);

                var offscreenBmp = new Bitmap(clampedScreenBounds.Width, clampedScreenBounds.Height, PixelFormat.Format32bppArgb);
                try
                {
                    bool ok;
                    using (Graphics graphics = Graphics.FromImage(offscreenBmp))
                    {
                        ok = ScreenCapture.TryCaptureWindowOffscreen(windowHandle, clampedScreenBounds, graphics, out _);
                    }

                    if (ok)
                    {
                        originX = clampedScreenBounds.X;
                        originY = clampedScreenBounds.Y;
                        return offscreenBmp;
                    }

                    offscreenBmp.Dispose();
                }
                catch
                {
                    offscreenBmp.Dispose();
                    // Fall back to desktop capture below.
                }
            }
        }

        var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        try
        {
            using Graphics graphics = Graphics.FromImage(bitmap);
            ScreenCapture.CopyFromScreenWithRetry(graphics, bounds);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    internal static IReadOnlyList<OcrTextItem> RecognizeBitmap(OcrEngine engine, Bitmap bitmap, int originX, int originY, double scale = 1.0)
    {
        using SoftwareBitmap softwareBitmap = ToSoftwareBitmap(bitmap);
        return RecognizeSoftwareBitmap(engine, softwareBitmap, originX, originY, scale);
    }

    private static IReadOnlyList<OcrTextItem> RecognizeSoftwareBitmap(OcrEngine engine, SoftwareBitmap softwareBitmap, int originX, int originY, double scale = 1.0)
    {
        double invScale = scale > 0 ? 1.0 / scale : 1.0;
        OcrResult result = engine.RecognizeAsync(softwareBitmap).AsTask().GetAwaiter().GetResult();

        var items = new List<OcrTextItem>();
        foreach (OcrLine line in result.Lines)
        {
            var rawWords = new List<OcrTextItem>(line.Words.Count);
            foreach (OcrWord word in line.Words)
            {
                string text = (word.Text ?? string.Empty).Trim();
                if (text.Length == 0) continue;

                Windows.Foundation.Rect rect = word.BoundingRect;
                int x = originX + (int)Math.Round(rect.X * invScale);
                int y = originY + (int)Math.Round(rect.Y * invScale);
                int w = Math.Max(1, (int)Math.Round(rect.Width * invScale));
                int h = Math.Max(1, (int)Math.Round(rect.Height * invScale));
                if (rect.Width <= 0 || rect.Height <= 0) continue;

                rawWords.Add(new OcrTextItem(text, x, y, w, h));
            }

            if (rawWords.Count > 0)
            {
                items.AddRange(MergeLineWords(rawWords));
            }
        }

        return items;
    }

    /// <summary>
    /// Merges adjacent OCR words on the same line into coherent clickable segments while keeping
    /// separate horizontal controls distinct when separated by a wide gap.
    /// </summary>
    internal static IReadOnlyList<OcrTextItem> MergeLineWords(IReadOnlyList<OcrTextItem> lineWords)
    {
        if (lineWords.Count <= 1) return lineWords;

        var ordered = lineWords.OrderBy(w => w.X).ThenBy(w => w.Y).ToList();
        var merged = new List<OcrTextItem>();

        var sb = new StringBuilder(ordered[0].Text);
        int minX = ordered[0].X;
        int minY = ordered[0].Y;
        int maxRight = ordered[0].X + ordered[0].Width;
        int maxBottom = ordered[0].Y + ordered[0].Height;
        int prevHeight = ordered[0].Height;

        for (int i = 1; i < ordered.Count; i++)
        {
            OcrTextItem cur = ordered[i];
            int gap = cur.X - maxRight;
            double threshold = Math.Max(prevHeight, cur.Height) * 1.25;

            if (gap <= threshold)
            {
                char prevChar = sb[^1];
                char nextChar = cur.Text[0];
                if (NeedsSpaceBetween(prevChar, nextChar))
                {
                    sb.Append(' ');
                }
                sb.Append(cur.Text);
                minX = Math.Min(minX, cur.X);
                minY = Math.Min(minY, cur.Y);
                maxRight = Math.Max(maxRight, cur.X + cur.Width);
                maxBottom = Math.Max(maxBottom, cur.Y + cur.Height);
                prevHeight = Math.Max(prevHeight, cur.Height);
            }
            else
            {
                merged.Add(new OcrTextItem(sb.ToString(), minX, minY, maxRight - minX, maxBottom - minY));
                sb.Clear();
                sb.Append(cur.Text);
                minX = cur.X;
                minY = cur.Y;
                maxRight = cur.X + cur.Width;
                maxBottom = cur.Y + cur.Height;
                prevHeight = cur.Height;
            }
        }

        merged.Add(new OcrTextItem(sb.ToString(), minX, minY, maxRight - minX, maxBottom - minY));
        return merged;
    }

    private static bool NeedsSpaceBetween(char left, char right)
    {
        if (IsCjkOrFullWidth(left) || IsCjkOrFullWidth(right)) return false;
        if (IsTightConnector(left) || IsTightConnector(right)) return false;
        return true;
    }

    private static bool IsTightConnector(char ch)
    {
        return char.IsPunctuation(ch)
            || ch is '=' or '+' or '~' or '|' or '<' or '>' or '$' or '^' or '`';
    }

    private static bool IsCjkOrFullWidth(char ch)
    {
        return (ch >= '\u4E00' && ch <= '\u9FFF')
            || (ch >= '\u3400' && ch <= '\u4DBF')
            || (ch >= '\u3000' && ch <= '\u303F')
            || (ch >= '\uFF00' && ch <= '\uFFEF');
    }

    internal static SoftwareBitmap ToSoftwareBitmap(Bitmap bitmap)
    {
        Rectangle rect = new(0, 0, bitmap.Width, bitmap.Height);
        BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            int rowBytes = Math.Abs(data.Stride) * bitmap.Height;
            byte[] pixels = new byte[rowBytes];
            Marshal.Copy(data.Scan0, pixels, 0, rowBytes);
            var buffer = CryptographicBuffer.CreateFromByteArray(pixels);
            return SoftwareBitmap.CreateCopyFromBuffer(
                buffer,
                BitmapPixelFormat.Bgra8,
                bitmap.Width,
                bitmap.Height,
                BitmapAlphaMode.Premultiplied);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    /// <summary>
    /// Drops OCR items whose center lies inside a matching UIA rectangle and whose text has a
    /// case-insensitive containment relation with the UIA node's Name or Value.
    /// Returns the remaining items ordered in reading order (top-to-bottom, then left-to-right).
    /// </summary>
    internal static IReadOnlyList<OcrTextItem> FilterAgainstUia(
        IEnumerable<OcrTextItem> ocrItems,
        IEnumerable<SnapshotElement> uiaElements)
    {
        ArgumentNullException.ThrowIfNull(ocrItems);
        ArgumentNullException.ThrowIfNull(uiaElements);

        var uiaList = uiaElements as IList<SnapshotElement> ?? uiaElements.ToList();
        var kept = new List<OcrTextItem>();

        foreach (OcrTextItem item in ocrItems)
        {
            string text = item.Text?.Trim() ?? string.Empty;
            if (text.Length == 0) continue;
            if (item.Width < 6 && item.Height < 8 && text.All(c => char.IsPunctuation(c) || char.IsSymbol(c))) continue;
            if (item.Width < 8 && item.Height < 8 && text.Length <= 1 && !IsCjkOrFullWidth(text[0])) continue;

            bool duplicate = false;
            long itemArea = Math.Max(1L, (long)item.Width * item.Height);
            foreach (SnapshotElement uia in uiaList)
            {
                bool inside =
                    item.CenterX >= uia.X &&
                    item.CenterX <= uia.X + uia.Width &&
                    item.CenterY >= uia.Y &&
                    item.CenterY <= uia.Y + uia.Height;
                if (!inside) continue;

                if (HasContainment(text, uia.Name) || HasContainment(text, uia.Value))
                {
                    duplicate = true;
                    break;
                }

                // Suppress OCR noise over compact text-bearing UIA controls (e.g. browser tabs/buttons)
                // even when OCR misreads mixed CJK/Latin glyphs.
                bool uiaHasText = !string.IsNullOrWhiteSpace(uia.Name) || !string.IsNullOrWhiteSpace(uia.Value);
                long uiaArea = (long)uia.Width * uia.Height;
                if (uiaHasText && !SnapshotEngine.IsContainerRole(uia.Role) && uiaArea > 0 && uiaArea <= 120_000)
                {
                    int overlapW = Math.Max(0, Math.Min(item.X + item.Width, uia.X + uia.Width) - Math.Max(item.X, uia.X));
                    int overlapH = Math.Max(0, Math.Min(item.Y + item.Height, uia.Y + uia.Height) - Math.Max(item.Y, uia.Y));
                    double coverage = (double)((long)overlapW * overlapH) / itemArea;
                    if (coverage >= 0.65)
                    {
                        duplicate = true;
                        break;
                    }
                }
            }

            if (!duplicate)
            {
                kept.Add(item with { Text = text });
            }
        }

        return kept
            .OrderBy(i => i.CenterY)
            .ThenBy(i => i.CenterX)
            .ThenBy(i => i.Y)
            .ThenBy(i => i.X)
            .ToList();
    }

    internal static bool HasContainment(string ocrText, string? uiaText)
    {
        if (string.IsNullOrWhiteSpace(ocrText) || string.IsNullOrWhiteSpace(uiaText)) return false;
        string a = ocrText.Trim();
        string b = uiaText.Trim();
        return a.Contains(b, StringComparison.OrdinalIgnoreCase) ||
               b.Contains(a, StringComparison.OrdinalIgnoreCase);
    }
}
