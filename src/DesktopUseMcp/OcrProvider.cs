// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace DesktopUseMcp;

public sealed record OcrTextItem(string Text, int X, int Y, int Width, int Height)
{
    public int CenterX => X + Width / 2;
    public int CenterY => Y + Height / 2;
}

public sealed record OcrRecognitionResult(string Status, IReadOnlyList<OcrTextItem> Items);

internal interface IOcrProvider
{
    OcrRecognitionResult Recognize(Rectangle screenBounds);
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

    public OcrRecognitionResult Recognize(Rectangle screenBounds)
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
            using Bitmap bitmap = CaptureRegion(screenBounds);
            double upscale = ComputeUpscaleFactor(bitmap.Width, bitmap.Height);
            IReadOnlyList<OcrTextItem> items;
            if (upscale > 1.0)
            {
                using Bitmap scaled = UpscaleBitmap(bitmap, upscale);
                items = RecognizeBitmap(engine, scaled, screenBounds.X, screenBounds.Y, upscale);
            }
            else
            {
                items = RecognizeBitmap(engine, bitmap, screenBounds.X, screenBounds.Y, 1.0);
            }

            return new OcrRecognitionResult(StatusOk, items);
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
        // Upscale cropped regions / small panels (<= 1280x720) by 2x to boost WinRT OCR accuracy on small fonts,
        // while staying safely below WinRT OcrEngine.MaxImageDimension.
        if (width <= 1280 && height <= 720 && Math.Max(width, height) * 2 <= 2800)
        {
            return 2.0;
        }

        return 1.0;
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

    private static Bitmap CaptureRegion(Rectangle bounds)
    {
        var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        try
        {
            using Graphics graphics = Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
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
        double invScale = scale > 0 ? 1.0 / scale : 1.0;
        using SoftwareBitmap softwareBitmap = ToSoftwareBitmap(bitmap);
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
        if (char.IsPunctuation(left) || char.IsPunctuation(right)) return false;
        return true;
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
            if (item.Width < 5 && item.Height < 7 && text.All(c => char.IsPunctuation(c) || char.IsSymbol(c))) continue;

            bool duplicate = false;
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
