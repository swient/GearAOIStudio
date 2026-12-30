using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GearAOIStudio.Models;
using GearAOIStudio.Services;
using Microsoft.Win32;
using OpenCvSharp;

namespace GearAOIStudio.ViewModels;

public partial class SingleInspectionViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".webp"];

    public ObservableCollection<string> SampleFiles { get; } = [];
    public ObservableCollection<DetectionBox> Detections { get; } = [];
    public ObservableCollection<GroundTruthBox> GroundTruths { get; } = [];
    public ObservableCollection<ChartDataPoint> ClassCountItems { get; } = [];

    [ObservableProperty] private string? _selectedSamplePath;
    [ObservableProperty] private string _currentImagePath = string.Empty;
    [ObservableProperty] private string _currentFileName = "尚未載入影像";
    [ObservableProperty] private BitmapSource? _currentImage;
    [ObservableProperty] private InspectionResult? _currentResult;
    [ObservableProperty] private DetectionBox? _selectedBox;
    [ObservableProperty] private InspectionStatus _status = InspectionStatus.Pending;
    [ObservableProperty] private bool _isAlertBorderVisible;
    [ObservableProperty] private bool _isBusy;

    [ObservableProperty] private bool _showBoxes = true;
    [ObservableProperty] private bool _showConfidence = true;
    [ObservableProperty] private bool _showCoordinates = true;
    [ObservableProperty] private bool _showGroundTruth = false;
    [ObservableProperty] private bool _hasGroundTruth;

    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private int _gear13Count;
    [ObservableProperty] private int _gear14Count;
    [ObservableProperty] private int _ngGearCount;
    [ObservableProperty] private double _inferenceMs;
    [ObservableProperty] private string _thresholdInfo = "Conf ≥ 0.25 | IoU = 0.45";
    [ObservableProperty] private string _reasonsText = "請載入齒輪影像開始檢測";

    public bool HasResult => CurrentResult != null;
    partial void OnCurrentResultChanged(InspectionResult? value) => OnPropertyChanged(nameof(HasResult));

    public SingleInspectionViewModel(MainViewModel main)
    {
        _main = main;
        LoadSampleFileList();
    }

    public void LoadSampleFileList()
    {
        SampleFiles.Clear();
        var dir = AppPaths.DefaultDatasetImagesPath;
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.GetFiles(dir)
                     .Where(f => ImageExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                     .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            SampleFiles.Add(file);
        }
    }

    partial void OnSelectedSamplePathChanged(string? value)
    {
        if (!string.IsNullOrEmpty(value) && File.Exists(value))
            _ = InspectFileAsync(value);
    }

    [RelayCommand]
    private async Task OpenImageAsync()
    {
        var dlg = new OpenFileDialog
        {
            Title = "選擇要檢測的齒輪影像",
            Filter = "影像檔案|*.png;*.jpg;*.jpeg;*.bmp;*.webp|所有檔案|*.*",
            InitialDirectory = Directory.Exists(AppPaths.DefaultDatasetImagesPath)
                ? AppPaths.DefaultDatasetImagesPath
                : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
        };
        if (dlg.ShowDialog() == true)
        {
            var path = dlg.FileName;
            if (!SampleFiles.Any(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase)))
                SampleFiles.Insert(0, path);

            if (string.Equals(SelectedSamplePath, path, StringComparison.OrdinalIgnoreCase))
                await InspectFileAsync(path);
            else
                SelectedSamplePath = path;
        }
    }

    [RelayCommand]
    private void PrevSample()
    {
        if (SampleFiles.Count == 0) return;
        int idx = SelectedSamplePath != null ? SampleFiles.IndexOf(SelectedSamplePath) : 0;
        idx = (idx - 1 + SampleFiles.Count) % SampleFiles.Count;
        SelectedSamplePath = SampleFiles[idx];
    }

    [RelayCommand]
    private void NextSample()
    {
        if (SampleFiles.Count == 0) return;
        int idx = SelectedSamplePath != null ? SampleFiles.IndexOf(SelectedSamplePath) : -1;
        idx = (idx + 1) % SampleFiles.Count;
        SelectedSamplePath = SampleFiles[idx];
    }

    public async Task InspectFileAsync(string filePath)
    {
        if (!_main.IsModelLoaded || IsBusy) return;
        IsBusy = true;
        _main.StatusBarMessage = $"正在檢測 {Path.GetFileName(filePath)} ...";

        try
        {
            var conf = _main.Settings.ConfidenceThreshold;
            var iou = _main.Settings.IouThreshold;
            var agnostic = _main.Settings.ClassAgnosticNms;
            var recipe = _main.ActiveRecipe.Clone();

            var payload = await Task.Run(() =>
            {
                using var mat = Cv2.ImRead(filePath, ImreadModes.Color);
                if (mat.Empty())
                    throw new InvalidOperationException("無法讀取影像檔案。");

                var bmp = ImageAnnotationService.MatToBitmapSource(mat);
                var (boxes, ms) = _main.Detector.Detect(mat, conf, iou, agnostic, out var rawCandidates);
                var result = _main.RuleEngine.Evaluate(
                    filePath, mat.Cols, mat.Rows, boxes, recipe,
                    _main.Detector.ModelName, conf, iou, ms);
                result.RawDetections = rawCandidates;

                var labelPath = Path.Combine(AppPaths.DefaultDatasetLabelsPath,
                    Path.GetFileNameWithoutExtension(filePath) + ".txt");
                var gts = File.Exists(labelPath)
                    ? EvaluationService.LoadYoloLabels(labelPath, mat.Cols, mat.Rows, _main.Detector.ClassNames)
                    : [];

                return (bmp, result, gts);
            });

            CurrentImagePath = filePath;
            CurrentFileName = payload.result.FileName;
            CurrentImage = payload.bmp;
            CurrentResult = payload.result;

            GroundTruths.Clear();
            foreach (var g in payload.gts) GroundTruths.Add(g);
            HasGroundTruth = GroundTruths.Count > 0;

            ApplyResultToUi(payload.result);
            _main.RecordInspectionResult(payload.result, "單張檢測", triggerAlert: true, includeInStatistics: false);
            _main.StatusBarMessage = $"完成檢測：{payload.result.FileName} — {payload.result.Status}（{payload.result.InferenceMs:F1} ms）";
        }
        catch (Exception ex)
        {
            _main.StatusBarMessage = $"檢測失敗：{ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>更換模型時清除單張檢測結果。</summary>
    public void ClearInspection()
    {
        CurrentResult = null;
        CurrentImage = null;
        CurrentImagePath = string.Empty;
        CurrentFileName = "尚未載入影像";
        SelectedBox = null;
        SelectedSamplePath = null;

        Detections.Clear();
        GroundTruths.Clear();
        HasGroundTruth = false;
        ClassCountItems.Clear();

        Status = InspectionStatus.Pending;
        IsAlertBorderVisible = false;
        TotalCount = 0;
        Gear13Count = 0;
        Gear14Count = 0;
        NgGearCount = 0;
        InferenceMs = 0;
        ThresholdInfo = $"Conf ≥ {_main.Settings.ConfidenceThreshold:F2}  |  IoU NMS = {_main.Settings.IouThreshold:F2}";
        ReasonsText = "模型已更換，單張檢測結果已清除，請重新選擇影像進行檢測";
        _main.StatusBarMessage = "模型已更換，單張與批次檢測結果已清除，請重新執行檢測。";
    }

    public void ReEvaluateWithActiveRecipe()
    {
        if (CurrentResult == null) return;
        _main.RuleEngine.ReEvaluateWithThresholds(
            CurrentResult, _main.ActiveRecipe,
            _main.Settings.ConfidenceThreshold, _main.Settings.IouThreshold, _main.Settings.ClassAgnosticNms);
        ApplyResultToUi(CurrentResult);
    }

    private void ApplyResultToUi(InspectionResult r)
    {
        Detections.Clear();
        foreach (var d in r.Detections) Detections.Add(d);

        Status = r.Status;
        IsAlertBorderVisible = r.Status == InspectionStatus.NG && _main.Settings.EnableVisualAlert;
        TotalCount = r.TotalCount;
        Gear13Count = r.Gear13Count;
        Gear14Count = r.Gear14Count;
        NgGearCount = r.NGGearCount;
        InferenceMs = r.InferenceMs;
        ThresholdInfo = $"Conf ≥ {r.ConfidenceThreshold:F2}  |  IoU NMS = {r.IouThreshold:F2}";
        ReasonsText = r.ReasonsSummary;

        ClassCountItems.Clear();
        ClassCountItems.Add(new ChartDataPoint { Label = "Gear13", Value = r.Gear13Count, DisplayValue = $"{r.Gear13Count} 顆", ColorHex = "#0F6CBD" });
        ClassCountItems.Add(new ChartDataPoint { Label = "Gear14", Value = r.Gear14Count, DisplayValue = $"{r.Gear14Count} 顆", ColorHex = "#038387" });
        ClassCountItems.Add(new ChartDataPoint { Label = "NGGear", Value = r.NGGearCount, DisplayValue = $"{r.NGGearCount} 顆", ColorHex = "#C42B1C" });
    }

    [RelayCommand]
    private void SaveAnnotatedImage()
    {
        if (CurrentResult == null || CurrentImage == null) return;
        var dlg = new SaveFileDialog
        {
            Title = "儲存標示後結果影像",
            FileName = $"{CurrentResult.Status}_{Path.GetFileNameWithoutExtension(CurrentResult.FileName)}.png",
            Filter = "PNG 影像|*.png|JPEG 影像|*.jpg|BMP 影像|*.bmp"
        };
        if (dlg.ShowDialog() == true)
        {
            var rendered = ImageAnnotationService.RenderAnnotatedBitmap(
                CurrentImage, CurrentResult, ShowConfidence, ShowCoordinates, true);
            ImageAnnotationService.SaveBitmapSource(rendered, dlg.FileName);
            _main.StatusBarMessage = $"已儲存標示影像：{dlg.FileName}";
        }
    }
}
