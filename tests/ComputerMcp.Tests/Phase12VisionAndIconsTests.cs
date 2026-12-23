// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using ComputerMcp.Gui;
using Xunit;

namespace ComputerMcp.Tests;

[CollectionDefinition("IconLibrary", DisableParallelization = true)]
public sealed class IconLibraryTestCollection { }

[Collection("IconLibrary")]
public sealed class Phase12VisionAndIconsTests
{
    private static byte[] CreatePngBytes(int width, int height, Color fill)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(fill);
        }

        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static string CreateTempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"cmcp-icons-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void CustomIconLibrary_DefaultDirectoryUsesAppBaseDataIcons()
    {
        string expected = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "data", "icons"));
        Assert.Equal(expected, Path.GetFullPath(IconMatcher.GetCustomIconsDirectory()));
    }

    [Fact]
    public void CustomIconLibrary_CrudRoundTripAndRestoreDefaultDirectory()
    {
        string originalDir = IconMatcher.GetCustomIconsDirectory();
        string tempDir = CreateTempDir();
        try
        {
            IconMatcher.SetCustomIconsDirectory(tempDir);
            Assert.Equal(Path.GetFullPath(tempDir), IconMatcher.GetCustomIconsDirectory());

            IReadOnlyList<IconMatcher.IconLibraryEntry> initial = IconMatcher.ListIcons();
            Assert.Equal(IconMatcher.BuiltInIcons.Length, initial.Count);
            Assert.All(initial, e =>
            {
                Assert.Equal("builtin", e.Source);
                Assert.True(e.Width > 0 && e.Height > 0);
                Assert.StartsWith("data:image/png;base64,", e.ThumbnailDataUri, StringComparison.Ordinal);
            });

            byte[] png16 = CreatePngBytes(16, 12, Color.CornflowerBlue);
            IconMatcher.IconLibraryEntry saved = IconMatcher.SaveCustomIcon("my_btn-01", png16);
            Assert.Equal("my_btn-01", saved.Name);
            Assert.Equal("custom", saved.Source);
            Assert.Equal(16, saved.Width);
            Assert.Equal(12, saved.Height);
            Assert.StartsWith("data:image/png;base64,", saved.ThumbnailDataUri, StringComparison.Ordinal);

            IReadOnlyList<IconMatcher.IconLibraryEntry> afterSave = IconMatcher.ListIcons();
            Assert.Contains(afterSave, e => e.Name == "my_btn-01" && e.Source == "custom" && e.Width == 16 && e.Height == 12);

            // Overwrite existing custom icon
            byte[] png20 = CreatePngBytes(20, 24, Color.DarkOrange);
            IconMatcher.IconLibraryEntry overwritten = IconMatcher.SaveCustomIcon("my_btn-01", png20);
            Assert.Equal(20, overwritten.Width);
            Assert.Equal(24, overwritten.Height);

            Assert.True(IconMatcher.DeleteCustomIcon("my_btn-01"));
            Assert.False(IconMatcher.DeleteCustomIcon("my_btn-01"));
            Assert.False(IconMatcher.DeleteCustomIcon("close"));

            IReadOnlyList<IconMatcher.IconLibraryEntry> afterDelete = IconMatcher.ListIcons();
            Assert.DoesNotContain(afterDelete, e => e.Name == "my_btn-01");
        }
        finally
        {
            IconMatcher.SetCustomIconsDirectory(originalDir);
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("../evil")]
    [InlineData("..\\evil")]
    [InlineData("sub/icon")]
    [InlineData("sub\\icon")]
    [InlineData("icon.png")]
    [InlineData("UpperCase")]
    [InlineData("bad name")]
    [InlineData("..")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")] // 65 chars
    public void CustomIconLibrary_RejectsInvalidNames(string invalidName)
    {
        string originalDir = IconMatcher.GetCustomIconsDirectory();
        string tempDir = CreateTempDir();
        try
        {
            IconMatcher.SetCustomIconsDirectory(tempDir);
            byte[] png = CreatePngBytes(8, 8, Color.White);

            Assert.Throws<ArgumentException>(() => IconMatcher.SaveCustomIcon(invalidName, png));
            Assert.Throws<ArgumentException>(() => IconMatcher.DeleteCustomIcon(invalidName));
        }
        finally
        {
            IconMatcher.SetCustomIconsDirectory(originalDir);
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void CustomIconLibrary_RejectsBuiltinCollisionAndInvalidPayloads()
    {
        string originalDir = IconMatcher.GetCustomIconsDirectory();
        string tempDir = CreateTempDir();
        try
        {
            IconMatcher.SetCustomIconsDirectory(tempDir);
            byte[] validPng = CreatePngBytes(12, 12, Color.Red);

            foreach (string builtin in IconMatcher.BuiltInIcons)
            {
                Assert.Throws<ArgumentException>(() => IconMatcher.SaveCustomIcon(builtin, validPng));
            }

            Assert.Throws<ArgumentException>(() => IconMatcher.SaveCustomIcon("empty_png", []));
            Assert.Throws<ArgumentException>(() => IconMatcher.SaveCustomIcon("too_big", new byte[256 * 1024 + 1]));
            Assert.Throws<ArgumentException>(() => IconMatcher.SaveCustomIcon("not_png", [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46]));

            byte[] corruptPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x00];
            Assert.Throws<ArgumentException>(() => IconMatcher.SaveCustomIcon("corrupt_png", corruptPng));

            Assert.Throws<ArgumentException>(() => IconMatcher.SetCustomIconsDirectory("   "));
        }
        finally
        {
            IconMatcher.SetCustomIconsDirectory(originalDir);
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void OcrProvider_ClampCropBounds_HandlesOverhangNegativeOriginAndDisjoint()
    {
        // Fully inside window
        Assert.Equal(
            new Rectangle(50, 40, 200, 100),
            OcrProvider.ClampCropBounds(new Rectangle(150, 240, 200, 100), 100, 200, 800, 600));

        // Overhang on all 4 sides
        Assert.Equal(
            new Rectangle(0, 0, 800, 600),
            OcrProvider.ClampCropBounds(new Rectangle(50, 150, 1000, 900), 100, 200, 800, 600));

        // Negative monitor origin with partial left/top overhang
        Assert.Equal(
            new Rectangle(0, 0, 150, 80),
            OcrProvider.ClampCropBounds(new Rectangle(-1970, -20, 200, 100), -1920, 0, 1920, 1080));

        // Completely disjoint
        Assert.Equal(
            Rectangle.Empty,
            OcrProvider.ClampCropBounds(new Rectangle(2000, 2000, 100, 100), 0, 0, 800, 600));

        // Invalid dimensions
        Assert.Equal(
            Rectangle.Empty,
            OcrProvider.ClampCropBounds(new Rectangle(0, 0, 0, 50), 0, 0, 800, 600));
        Assert.Equal(
            Rectangle.Empty,
            OcrProvider.ClampCropBounds(new Rectangle(0, 0, 50, 50), 0, 0, 0, 600));
    }

    [Fact]
    public void SnapshotEngine_PassesTargetHwndToOcrProvider()
    {
        const long expectedHwnd = 0x123456;
        var root = new StubUiaNode("Window", "OccludedTarget", 100, 100, 600, 400, []);
        var target = new TargetWindowInfo(expectedHwnd, "OccludedTarget", 1.0, new Rectangle(100, 100, 600, 400));
        var ocr = new CapturingOcrProvider();

        var engine = new SnapshotEngine(new StubTreeReader(root), ocr, new StubWindowResolver(target));
        SnapshotResult result = engine.GetSnapshotResult(new SnapshotOptions { OcrMode = "force" });

        Assert.Equal("ok", result.Status);
        Assert.Equal((nint)expectedHwnd, ocr.LastWindowHandle);
        Assert.Equal(new Rectangle(100, 100, 600, 400), ocr.LastBounds);
    }

    [Theory]
    [InlineData(1.0f, 1.0)]
    [InlineData(1.0f, 1.25)]
    [InlineData(1.25f, 1.5)]
    public void IconMatcher_ThinCloseTemplateAndNms_MatchesThinSegoeStyleCloseGlyph(float strokeWidth, double dpiScale)
    {
        int iconSize = (int)Math.Round(24 * dpiScale);
        int pad = (int)Math.Round(6 * dpiScale);
        int hayW = 160;
        int hayH = 120;
        int placeX = 90;
        int placeY = 24;

        using var bmp = new Bitmap(hayW, hayH, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            // Light theme background with dark thin X (simulating Segoe Fluent Icons close glyph)
            g.Clear(Color.FromArgb(245, 245, 245));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.FromArgb(30, 30, 30), strokeWidth);
            g.DrawLine(pen, placeX + pad, placeY + pad, placeX + iconSize - pad, placeY + iconSize - pad);
            g.DrawLine(pen, placeX + iconSize - pad, placeY + pad, placeX + pad, placeY + iconSize - pad);
        }

        IconMatcher.GrayImage hay = IconMatcher.ToGrayImage(bmp);
        IconMatcher.GrayImage thinTpl = IconMatcher.CreateThinCloseTemplate();
        IconMatcher.GrayImage baseTpl = IconMatcher.CreateBuiltInTemplate("close");

        double[] scales = [0.65, 0.8, 1.0, 1.25, 1.5];
        var primaryMatches = IconMatcher.MatchTemplateInGray(hay, baseTpl, 0, 0, threshold: 0.68, maxResults: 5, scales: scales, allowInverted: true);
        var thinMatches = IconMatcher.MatchTemplateInGray(hay, thinTpl, 0, 0, threshold: 0.68, maxResults: 5, scales: scales, allowInverted: true);
        var merged = IconMatcher.MergeMatchesWithNms(primaryMatches, thinMatches, limit: 5);

        Assert.NotEmpty(merged);
        int expectedCenterX = placeX + iconSize / 2;
        int expectedCenterY = placeY + iconSize / 2;
        Assert.InRange(merged[0].CenterX, expectedCenterX - 3, expectedCenterX + 3);
        Assert.InRange(merged[0].CenterY, expectedCenterY - 3, expectedCenterY + 3);
        Assert.Single(merged); // NMS deduplicates overlapping primary + thin hits
    }

    private sealed class StubUiaNode(string role, string name, double x, double y, double w, double h, IReadOnlyList<IUiaNode> children) : IUiaNode
    {
        public string Name => name;
        public string Role => role;
        public string Value => string.Empty;
        public bool IsOffscreen => false;
        public bool IsKeyboardFocusable => false;
        public double RectX => x;
        public double RectY => y;
        public double RectWidth => w;
        public double RectHeight => h;
        public IEnumerable<IUiaNode> GetChildren() => children;
    }

    private sealed class StubTreeReader(IUiaNode root) : IUiaTreeReader
    {
        public IUiaNode GetRoot(long hwnd) => root;
    }

    private sealed class StubWindowResolver(TargetWindowInfo target) : IWindowResolver
    {
        public TargetWindowInfo Resolve(SnapshotOptions options) => target;
    }

    private sealed class CapturingOcrProvider : IOcrProvider
    {
        public Rectangle LastBounds { get; private set; }
        public nint LastWindowHandle { get; private set; }

        public OcrRecognitionResult Recognize(Rectangle screenBounds)
        {
            LastBounds = screenBounds;
            LastWindowHandle = 0;
            return new OcrRecognitionResult(OcrProvider.StatusOk, []);
        }

        public OcrRecognitionResult Recognize(Rectangle screenBounds, nint windowHandle)
        {
            LastBounds = screenBounds;
            LastWindowHandle = windowHandle;
            return new OcrRecognitionResult(OcrProvider.StatusOk, []);
        }
    }
}
