// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 Antigravity (Google DeepMind) & enginepa

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

namespace DesktopUseMcp;

public static class ScreenCapture
{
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

    public static CaptureResult Capture(
        int? displayIndex = null,
        bool allMonitors = false,
        int? x = null,
        int? y = null,
        int? width = null,
        int? height = null,
        int maxWidth = 0,
        string format = "jpeg",
        int quality = 88,
        bool includeCursor = true,
        string? savePath = null)
    {
        Rectangle bounds;
        if (x.HasValue && y.HasValue && width.HasValue && height.HasValue)
        {
            bounds = new Rectangle(x.Value, y.Value, Math.Max(1, width.Value), Math.Max(1, height.Value));
        }
        else if (allMonitors)
        {
            bounds = SystemInformation.VirtualScreen;
        }
        else
        {
            var screens = Screen.AllScreens;
            Screen target = displayIndex.HasValue && displayIndex.Value >= 0 && displayIndex.Value < screens.Length
                ? screens[displayIndex.Value]
                : (Screen.PrimaryScreen ?? screens[0]);
            bounds = target.Bounds;
        }

        NativeInput.GetCursorPos(out var cursorPt);

        using var rawBmp = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(rawBmp))
        {
            g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);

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
                encParams.Param[0] = new EncoderParameter(Encoder.Quality, Math.Clamp(quality, 30, 100));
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
}
