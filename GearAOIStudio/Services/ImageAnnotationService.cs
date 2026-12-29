using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GearAOIStudio.Models;
using OpenCvSharp;
using Rect = System.Windows.Rect;

namespace GearAOIStudio.Services;

public static class ImageAnnotationService
{
    private static readonly Typeface UiTypeface = new(new FontFamily("Microsoft JhengHei UI, Segoe UI"),
        FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    public static Color GetClassColor(string className, bool isWrongPart = false, bool isDefect = false)
    {
        if (isDefect) return Color.FromRgb(0xC4, 0x2B, 0x1C);
        if (isWrongPart) return Color.FromRgb(0xD8, 0x3B, 0x01);

        return className switch
        {
            "Gear13" => Color.FromRgb(0x0F, 0x6C, 0xBD),
            "Gear14" => Color.FromRgb(0x03, 0x83, 0x87),
            "NGGear" => Color.FromRgb(0xC4, 0x2B, 0x1C),
            _ => Color.FromRgb(0x5C, 0x2D, 0x91)
        };
    }

    public static BitmapSource MatToBitmapSource(Mat mat)
    {
        if (mat.Empty())
            throw new ArgumentException("影像為空。");

        Mat bgr = mat;
        bool disposeBgr = false;
        if (mat.Channels() == 1)
        {
            bgr = new Mat();
            Cv2.CvtColor(mat, bgr, ColorConversionCodes.GRAY2BGR);
            disposeBgr = true;
        }
        else if (mat.Channels() == 4)
        {
            bgr = new Mat();
            Cv2.CvtColor(mat, bgr, ColorConversionCodes.BGRA2BGR);
            disposeBgr = true;
        }

        try
        {
            int stride = (int)bgr.Step();
            int bufferSize = stride * bgr.Rows;
            var bmp = BitmapSource.Create(
                bgr.Cols,
                bgr.Rows,
                96,
                96,
                PixelFormats.Bgr24,
                null,
                bgr.Data,
                bufferSize,
                stride);
            bmp.Freeze();
            return bmp;
        }
        finally
        {
            if (disposeBgr)
                bgr.Dispose();
        }
    }

    public static BitmapSource LoadBitmapForDisplay(string filePath)
    {
        using var mat = Cv2.ImRead(filePath, ImreadModes.Color);
        return MatToBitmapSource(mat);
    }

    public static BitmapSource RenderAnnotatedBitmap(
        BitmapSource source,
        InspectionResult result,
        bool showConfidence = true,
        bool showCoordinates = true,
        bool showStatusBanner = true)
    {
        int w = source.PixelWidth;
        int h = source.PixelHeight;
        double scale = Math.Max(1.0, Math.Min(w, h) / 720.0);

        var visual = new DrawingVisual();
        RenderOptions.SetEdgeMode(visual, EdgeMode.Unspecified);
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.Grayscale);
        TextOptions.SetTextFormattingMode(visual, TextFormattingMode.Ideal);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(source, new Rect(0, 0, w, h));

            // Draw bounding boxes (F01 / F02 / F03 / F06)
            double penThickness = Math.Max(2.5, 2.8 * scale);
            double fontSize = Math.Max(13, 16 * scale);
            double padX = 6 * scale;
            double padY = 3 * scale;

            foreach (var box in result.Detections)
            {
                var color = GetClassColor(box.ClassName, box.IsWrongPart, box.IsDefect);
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                var pen = new Pen(brush, penThickness);
                pen.Freeze();

                var rect = new Rect(box.X1, box.Y1, Math.Max(1, box.Width), Math.Max(1, box.Height));
                // Subtle translucent fill for defect/wrong-part highlighting
                if (box.IsDefect || box.IsWrongPart)
                {
                    var fill = new SolidColorBrush(Color.FromArgb(40, color.R, color.G, color.B));
                    fill.Freeze();
                    dc.DrawRectangle(fill, pen, rect);
                }
                else
                {
                    dc.DrawRectangle(null, pen, rect);
                }

                // Label text
                string tag = box.IsDefect ? " [瑕疵]" : box.IsWrongPart ? " [錯件]" : string.Empty;
                string label = showConfidence
                    ? $"#{box.Index} {box.ClassName}{tag}  {box.Confidence:P1}"
                    : $"#{box.Index} {box.ClassName}{tag}";
                if (showCoordinates)
                    label += $"  ({box.X1:F0}, {box.Y1:F0}, {box.X2:F0}, {box.Y2:F0})";

                var formatted = new FormattedText(
                    label,
                    CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    UiTypeface,
                    fontSize,
                    Brushes.White,
                    1.0);

                double labelW = formatted.Width + padX * 2;
                double labelH = formatted.Height + padY * 2;
                double labelX = Math.Clamp(box.X1, 0, Math.Max(0, w - labelW));
                double labelY = box.Y1 - labelH >= 0 ? box.Y1 - labelH : box.Y1 + 2;

                dc.DrawRoundedRectangle(brush, null, new Rect(labelX, labelY, labelW, labelH), 4 * scale, 4 * scale);
                dc.DrawText(formatted, new System.Windows.Point(labelX + padX, labelY + padY));
            }

            // Status summary header banner (F06 / F14 / F19)
            if (showStatusBanner)
            {
                bool isNg = result.Status == InspectionStatus.NG;
                var bannerColor = isNg
                    ? Color.FromArgb(228, 0xC4, 0x2B, 0x1C)
                    : Color.FromArgb(220, 0x0E, 0x70, 0x0E);
                var bannerBrush = new SolidColorBrush(bannerColor);
                bannerBrush.Freeze();

                double bannerH = Math.Max(46, 54 * scale);
                dc.DrawRectangle(bannerBrush, null, new Rect(0, 0, w, bannerH));

                string statusText = isNg ? "NG 不合格" : "OK 合格";
                string bannerText = $"{statusText}  |  總數: {result.TotalCount}  |  {result.ClassCountsSummary}  |  Conf ≥ {result.ConfidenceThreshold:F2}  IoU={result.IouThreshold:F2}";
                if (isNg && result.FailureReasons.Count > 0)
                    bannerText += $"  |  {string.Join("；", result.FailureReasons)}";

                var headerFt = new FormattedText(
                    bannerText,
                    CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    UiTypeface,
                    Math.Max(14, 18 * scale),
                    Brushes.White,
                    1.0)
                {
                    MaxTextWidth = Math.Max(100, w - 32 * scale),
                    Trimming = TextTrimming.CharacterEllipsis
                };

                dc.DrawText(headerFt, new System.Windows.Point(16 * scale, (bannerH - headerFt.Height) / 2.0));

                // NG border frame alert
                if (isNg)
                {
                    var borderPen = new Pen(bannerBrush, Math.Max(6, 10 * scale));
                    borderPen.Freeze();
                    dc.DrawRectangle(null, borderPen, new Rect(0, 0, w, h));
                }
            }
        }

        var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    public static void SaveAnnotatedImage(
        string sourcePath,
        string outputPath,
        InspectionResult result,
        bool showConfidence = true,
        bool showCoordinates = true)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var source = LoadBitmapForDisplay(sourcePath);
        var rendered = RenderAnnotatedBitmap(source, result, showConfidence, showCoordinates, true);
        SaveBitmapSource(rendered, outputPath);
    }

    public static void SaveBitmapSource(BitmapSource bitmap, string outputPath)
    {
        var ext = Path.GetExtension(outputPath).ToLowerInvariant();
        BitmapEncoder encoder = ext switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = 92 },
            ".bmp" => new BmpBitmapEncoder(),
            _ => new PngBitmapEncoder()
        };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write);
        encoder.Save(fs);
    }
}
