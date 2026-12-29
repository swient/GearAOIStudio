using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GearAOIStudio.Models;
using GearAOIStudio.Services;
using Microsoft.Win32;

namespace GearAOIStudio.ViewModels;

public partial class EvaluationViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private CancellationTokenSource? _cts;

    public ObservableCollection<ClassEvaluationMetrics> ClassMetrics { get; } = [];
    public ObservableCollection<MisjudgedCase> DefectMissedCases { get; } = [];
    public ObservableCollection<MisjudgedCase> MisjudgedCases { get; } = [];
    public ObservableCollection<MisjudgedCase> DetectionErrors { get; } = [];
    public ObservableCollection<ChartDataPoint> MetricChartItems { get; } = [];
    public ObservableCollection<ChartDataPoint> CountAccChartItems { get; } = [];
    public ObservableCollection<ChartDataPoint> ClassPrecisionItems { get; } = [];
    public ObservableCollection<ChartDataPoint> ClassRecallItems { get; } = [];
    public ObservableCollection<ChartDataPoint> ClassAp50Items { get; } = [];
    public ObservableCollection<ChartDataPoint> ClassAp50To95Items { get; } = [];

    [ObservableProperty] private string _imagesFolder;
    [ObservableProperty] private string _labelsFolder;
    [ObservableProperty] private bool _isEvaluating;
    [ObservableProperty] private int _progressCurrent;
    [ObservableProperty] private int _progressTotal = 1;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private EvaluationSummary? _summary;
    [ObservableProperty] private bool _hasSummary;
    public ObservableCollection<ConfusionMatrixRow> ConfusionMatrixRows { get; } = [];
    [ObservableProperty] private int _selectedTabIndex;

    public bool IsPerClassMetricsTab => SelectedTabIndex == 0;
    partial void OnSelectedTabIndexChanged(int value) => OnPropertyChanged(nameof(IsPerClassMetricsTab));

    // Preview panel for inspecting errors/missed cases
    [ObservableProperty] private BitmapSource? _previewImage;
    public ObservableCollection<DetectionBox> PreviewDetections { get; } = [];
    public ObservableCollection<GroundTruthBox> PreviewGroundTruths { get; } = [];

    [ObservableProperty] private MisjudgedCase? _selectedErrorCase;
    [ObservableProperty] private DetectionBox? _previewSelectedBox;
    [ObservableProperty] private GroundTruthBox? _previewSelectedGroundTruth;

    public EvaluationViewModel(MainViewModel main)
    {
        _main = main;
        _imagesFolder = AppPaths.DefaultDatasetImagesPath;
        _labelsFolder = AppPaths.DefaultDatasetLabelsPath;
    }

    partial void OnSelectedErrorCaseChanged(MisjudgedCase? value)
    {
        PreviewSelectedBox = null;
        PreviewSelectedGroundTruth = null;
        if (value == null || Summary == null) return;
        var row = Summary.ImageRows.FirstOrDefault(r => r.FilePath == value.FilePath);
        if (row != null)
            LoadPreview(row.FilePath, row.Result);
    }

    private void LoadPreview(string filePath, InspectionResult result)
    {
        if (!File.Exists(filePath)) return;
        PreviewDetections.Clear();
        foreach (var d in result.Detections)
        {
            // 評估僅呈現模型原始預測，不標示錯件／瑕疵判定
            PreviewDetections.Add(new DetectionBox
            {
                Index = d.Index,
                ClassId = d.ClassId,
                ClassName = d.ClassName,
                Confidence = d.Confidence,
                X1 = d.X1,
                Y1 = d.Y1,
                X2 = d.X2,
                Y2 = d.Y2
            });
        }

        var err = SelectedErrorCase;
        if (err is { HasBox: true, IsGroundTruth: false })
        {
            PreviewSelectedBox = PreviewDetections.FirstOrDefault(d =>
                Math.Abs(d.X1 - err.X1) < 1 && Math.Abs(d.Y1 - err.Y1) < 1 &&
                Math.Abs(d.X2 - err.X2) < 1 && Math.Abs(d.Y2 - err.Y2) < 1);
        }

        Task.Run(() =>
        {
            var bmp = ImageAnnotationService.LoadBitmapForDisplay(filePath);
            var labelPath = Path.Combine(LabelsFolder, Path.GetFileNameWithoutExtension(filePath) + ".txt");
            var gts = File.Exists(labelPath)
                ? EvaluationService.LoadYoloLabels(labelPath, bmp.PixelWidth, bmp.PixelHeight, _main.Detector.ClassNames)
                : [];

            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                PreviewImage = bmp;
                PreviewGroundTruths.Clear();
                foreach (var g in gts) PreviewGroundTruths.Add(g);

                var gtErr = SelectedErrorCase;
                if (gtErr is { HasBox: true, IsGroundTruth: true })
                {
                    PreviewSelectedGroundTruth = PreviewGroundTruths.FirstOrDefault(g =>
                        Math.Abs(g.X1 - gtErr.X1) < 1 && Math.Abs(g.Y1 - gtErr.Y1) < 1 &&
                        Math.Abs(g.X2 - gtErr.X2) < 1 && Math.Abs(g.Y2 - gtErr.Y2) < 1);
                }
            });
        });
    }

    [RelayCommand]
    private void BrowseImagesFolder()
    {
        var dlg = new OpenFolderDialog { Title = "選擇驗證集影像資料夾", InitialDirectory = ImagesFolder };
        if (dlg.ShowDialog() == true) ImagesFolder = dlg.FolderName;
    }

    [RelayCommand]
    private void BrowseLabelsFolder()
    {
        var dlg = new OpenFolderDialog { Title = "選擇 YOLO 標註 labels 資料夾", InitialDirectory = LabelsFolder };
        if (dlg.ShowDialog() == true) LabelsFolder = dlg.FolderName;
    }

    /// <summary>若已有評估結果，重新執行完整評估（用於模型變更後）。</summary>
    public void ReRunEvaluationIfAvailable()
    {
        if (Summary == null || IsEvaluating || !_main.IsModelLoaded) return;
        _ = RunEvaluationAsync();
    }

    /// <summary>使用快取候選框依目前配方與推論參數重新計算評估報告（不重新推論）。</summary>
    public void RefreshFromCache()
    {
        if (Summary == null || IsEvaluating) return;

        var result = _main.EvaluationService.ReEvaluateWithParameters(
            Summary, _main.ActiveRecipe,
            _main.Settings.ConfidenceThreshold, _main.Settings.IouThreshold, _main.Settings.ClassAgnosticNms);

        if (result == null)
        {
            // 模型已更換或無快取可用，才重新執行推論
            ReRunEvaluationIfAvailable();
            return;
        }

        ApplyEvaluationResult(result);
        _main.StatusBarMessage = "已依目前配方與推論參數刷新評估報告（未重新推論）";
    }

    /// <summary>相容舊呼叫名稱。</summary>
    public void RefreshWithActiveRecipe() => RefreshFromCache();

    [RelayCommand]
    private async Task RunEvaluationAsync()
    {
        if (!_main.IsModelLoaded || IsEvaluating) return;
        if (!Directory.Exists(ImagesFolder))
        {
            StatusText = $"找不到影像資料夾：{ImagesFolder}";
            return;
        }

        _cts = new CancellationTokenSource();
        IsEvaluating = true;
        ProgressCurrent = 0;

        var conf = _main.Settings.ConfidenceThreshold;
        var iou = _main.Settings.IouThreshold;
        var agnostic = _main.Settings.ClassAgnosticNms;
        var recipe = _main.ActiveRecipe.Clone();
        var imgDir = ImagesFolder;
        var lblDir = LabelsFolder;

        try
        {
            var progress = new Progress<(int Current, int Total, string FileName)>(p =>
            {
                ProgressTotal = Math.Max(1, p.Total);
                ProgressCurrent = p.Current;
                StatusText = $"評估中 ({p.Current}/{p.Total})：{p.FileName}";
            });

            var result = await Task.Run(() =>
                _main.EvaluationService.EvaluateDataset(imgDir, lblDir, recipe, conf, iou, agnostic, progress, _cts.Token));

            ApplyEvaluationResult(result);
        }
        catch (OperationCanceledException)
        {
            StatusText = "已取消評估";
        }
        catch (Exception ex)
        {
            StatusText = $"評估失敗：{ex.Message}";
        }
        finally
        {
            IsEvaluating = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void ApplyEvaluationResult(EvaluationSummary result)
    {
        Summary = result;
        HasSummary = true;
        BuildConfusionMatrix(result);

        ClassMetrics.Clear();
        CountAccChartItems.Clear();
        ClassPrecisionItems.Clear();
        ClassRecallItems.Clear();
        ClassAp50Items.Clear();
        ClassAp50To95Items.Clear();
        foreach (var cm in result.ClassMetrics)
        {
            ClassMetrics.Add(cm);
            string hex = cm.ClassName switch
            {
                "Gear13" => "#0F6CBD",
                "Gear14" => "#038387",
                "NGGear" => "#C42B1C",
                _ => "#5C2D91"
            };
            CountAccChartItems.Add(new ChartDataPoint
            {
                Label = $"{cm.ClassName}",
                Value = cm.ClassCountAccuracy * 100.0,
                DisplayValue = $"{cm.ClassCountAccuracy:P1}",
                ColorHex = hex
            });
            ClassPrecisionItems.Add(new ChartDataPoint
            {
                Label = cm.ClassName,
                Value = cm.Precision * 100.0,
                DisplayValue = $"{cm.Precision:P1}",
                ColorHex = hex
            });
            ClassRecallItems.Add(new ChartDataPoint
            {
                Label = cm.ClassName,
                Value = cm.Recall * 100.0,
                DisplayValue = $"{cm.Recall:P1}",
                ColorHex = hex
            });
            ClassAp50Items.Add(new ChartDataPoint
            {
                Label = cm.ClassName,
                Value = cm.Ap50 * 100.0,
                DisplayValue = $"{cm.Ap50:P1}",
                ColorHex = hex
            });
            ClassAp50To95Items.Add(new ChartDataPoint
            {
                Label = cm.ClassName,
                Value = cm.Ap50To95 * 100.0,
                DisplayValue = $"{cm.Ap50To95:P1}",
                ColorHex = hex
            });
        }

        MetricChartItems.Clear();
        MetricChartItems.Add(new ChartDataPoint { Label = "Precision", Value = result.Precision * 100, DisplayValue = $"{result.Precision:P1}", ColorHex = "#0F6CBD" });
        MetricChartItems.Add(new ChartDataPoint { Label = "Recall", Value = result.Recall * 100, DisplayValue = $"{result.Recall:P1}", ColorHex = "#038387" });
        MetricChartItems.Add(new ChartDataPoint { Label = "mAP@50", Value = result.Map50 * 100, DisplayValue = $"{result.Map50:P1}", ColorHex = "#107C10" });
        MetricChartItems.Add(new ChartDataPoint { Label = "mAP@50-95", Value = result.Map50To95 * 100, DisplayValue = $"{result.Map50To95:P1}", ColorHex = "#5C2D91" });
        MetricChartItems.Add(new ChartDataPoint { Label = "總計數正確率", Value = result.TotalCountAccuracy * 100, DisplayValue = $"{result.TotalCountAccuracy:P1}", ColorHex = "#0078D4" });
        MetricChartItems.Add(new ChartDataPoint { Label = "合格判定正確率", Value = result.JudgmentAccuracy * 100, DisplayValue = $"{result.JudgmentAccuracy:P1}", ColorHex = "#CA5010" });

        DefectMissedCases.Clear();
        foreach (var m in result.DefectMissedCases) DefectMissedCases.Add(m);

        MisjudgedCases.Clear();
        foreach (var m in result.MisjudgedCases) MisjudgedCases.Add(m);

        DetectionErrors.Clear();
        foreach (var e in result.DetectionErrors) DetectionErrors.Add(e);

        // Preview a defect miss automatically
        SelectedErrorCase = result.DefectMissedCases.Count > 0 ? result.DefectMissedCases[0] : null;

        StatusText = $"評估完成（{result.TotalImages} 張，平均 {result.MeanInferenceMs:F1} ms/張）｜mAP@50 = {result.Map50:P1}｜合格判定正確率 = {result.JudgmentAccuracy:P1}";
        _main.StatusBarMessage = StatusText;
    }

    private void BuildConfusionMatrix(EvaluationSummary summary)
    {
        ConfusionMatrixRows.Clear();
        var cm = summary.ConfusionMatrix;
        if (cm == null || cm.Cells.Count == 0) return;

        var labels = cm.Labels.Concat([cm.BackgroundLabel]).ToList();

        // 標題列：實際（列）＼預測（欄）
        var headerRow = new ConfusionMatrixRow();
        headerRow.Cells.Add(MakeHeaderCell("實際＼預測"));
        foreach (var label in labels)
            headerRow.Cells.Add(MakeHeaderCell(label));
        ConfusionMatrixRows.Add(headerRow);

        for (int r = 0; r < cm.Cells.Count && r < labels.Count; r++)
        {
            var displayRow = new ConfusionMatrixRow();
            displayRow.Cells.Add(MakeHeaderCell(labels[r]));

            var cells = cm.Cells[r];
            int rowSum = 0;
            for (int c = 0; c < labels.Count; c++)
                rowSum += c < cells.Length ? cells[c] : 0;

            for (int c = 0; c < labels.Count; c++)
            {
                int count = c < cells.Length ? cells[c] : 0;
                double pct = rowSum > 0 ? (double)count / rowSum : 0;
                bool isDiagonal = r == c && r < cm.Labels.Count;
                Color baseColor = isDiagonal
                    ? Color.FromRgb(0x10, 0x7C, 0x10)
                    : Color.FromRgb(0xC4, 0x2B, 0x1C);
                byte alpha = (byte)Math.Clamp(pct * 190, 0, 190);
                Brush bg = count > 0
                    ? new SolidColorBrush(Color.FromArgb(alpha, baseColor.R, baseColor.G, baseColor.B))
                    : new SolidColorBrush(Color.FromArgb(0x14, 0x80, 0x80, 0x80));
                bg.Freeze();
                Brush fg = pct >= 0.5
                    ? Brushes.White
                    : new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30));

                displayRow.Cells.Add(new ConfusionMatrixCell
                {
                    Text = $"{pct * 100:F1}%",
                    Background = bg,
                    Foreground = fg
                });
            }
            ConfusionMatrixRows.Add(displayRow);
        }
    }

    private static ConfusionMatrixCell MakeHeaderCell(string text)
    {
        var headerBrush = new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x60));
        headerBrush.Freeze();
        return new ConfusionMatrixCell
        {
            Text = text,
            Background = Brushes.Transparent,
            Foreground = headerBrush,
            IsHeader = true
        };
    }

    [RelayCommand]
    private void CancelEvaluation() => _cts?.Cancel();

    [RelayCommand]
    private void ExportEvaluationExcel()
    {
        if (Summary == null) return;
        var dlg = new SaveFileDialog
        {
            Title = "匯出模型評估報告 Excel",
            FileName = $"AOI_EvaluationReport_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx",
            Filter = "Excel 活頁簿|*.xlsx"
        };
        if (dlg.ShowDialog() == true)
        {
            _main.ExportService.ExportEvaluationToExcel(Summary, dlg.FileName);
            _main.StatusBarMessage = $"已匯出模型評估報告：{dlg.FileName}";
        }
    }
}
