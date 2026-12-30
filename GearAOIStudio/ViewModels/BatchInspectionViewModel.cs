using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GearAOIStudio.Models;
using GearAOIStudio.Services;
using Microsoft.Win32;
using OpenCvSharp;

namespace GearAOIStudio.ViewModels;

public partial class BatchInspectionViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".webp"];
    private CancellationTokenSource? _cts;
    private readonly List<InspectionResult> _allResults = [];

    public ObservableCollection<InspectionResult> FilteredResults { get; } = [];
    public ObservableCollection<DetectionBox> SelectedDetections { get; } = [];
    public string[] FilterOptions { get; } = ["全部", "僅 NG", "僅 OK", "外觀瑕疵", "錯件混料", "數量異常"];

    [ObservableProperty] private string _folderPath;
    [ObservableProperty] private string _selectedFilter = "全部";
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private int _progressCurrent;
    [ObservableProperty] private int _progressTotal = 1;
    [ObservableProperty] private string _progressText = "尚未執行批次檢測";

    [ObservableProperty] private int _totalCount;
    [ObservableProperty] private int _okCount;
    [ObservableProperty] private int _ngCount;
    [ObservableProperty] private double _passRate;
    [ObservableProperty] private double _avgInferenceMs;

    [ObservableProperty] private InspectionResult? _selectedResult;
    [ObservableProperty] private BitmapSource? _selectedImage;
    [ObservableProperty] private bool _isSelectedNg;
    [ObservableProperty] private DetectionBox? _selectedBox;

    public BatchInspectionViewModel(MainViewModel main)
    {
        _main = main;
        _folderPath = Directory.Exists(AppPaths.DefaultDatasetImagesPath)
            ? AppPaths.DefaultDatasetImagesPath
            : Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
    }

    partial void OnSelectedFilterChanged(string value) => ApplyFilter();

    private bool _discardPendingResults;

    /// <summary>選擇／輸入新的影像資料夾時，自動清除既有的批次檢測結果。</summary>
    partial void OnFolderPathChanged(string value) => ClearBatchResults(value);

    private void ClearBatchResults(string? newFolder)
    {
        if (IsRunning || _allResults.Count == 0) return;

        ResetBatchResults();
        ProgressText = $"已切換影像資料夾（{newFolder}），舊的批次檢測結果已清除";
        _main.StatusBarMessage = ProgressText;
    }

    /// <summary>更換模型時清除批次檢測結果（保留資料夾設定），避免舊模型結果誤導。</summary>
    public void ClearInspectionResults()
    {
        bool hadResults = _allResults.Count > 0;

        if (IsRunning)
        {
            _discardPendingResults = true;
            _cts?.Cancel();
            _cts = null;
            IsRunning = false;
        }

        ResetBatchResults();
        if (hadResults)
        {
            ProgressText = "模型已更換，批次檢測結果已清除，請重新執行批次檢測";
            _main.StatusBarMessage = ProgressText;
        }
    }

    private void ResetBatchResults()
    {
        _allResults.Clear();
        FilteredResults.Clear();
        SelectedResult = null;
        SelectedBox = null;
        SelectedDetections.Clear();
        SelectedImage = null;
        IsSelectedNg = false;
        UpdateSummary();
        ProgressCurrent = 0;
        ProgressTotal = 1;
        _main.ReplaceSessionResults(_allResults);
    }

    partial void OnSelectedResultChanged(InspectionResult? value)
    {
        SelectedBox = null;
        SelectedDetections.Clear();
        if (value == null)
        {
            SelectedImage = null;
            IsSelectedNg = false;
            return;
        }

        foreach (var d in value.Detections) SelectedDetections.Add(d);
        IsSelectedNg = value.Status == InspectionStatus.NG && _main.Settings.EnableVisualAlert;

        if (!string.IsNullOrEmpty(value.FilePath) && File.Exists(value.FilePath))
        {
            Task.Run(() =>
            {
                try
                {
                    var bmp = ImageAnnotationService.LoadBitmapForDisplay(value.FilePath);
                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        if (SelectedResult == value)
                            SelectedImage = bmp;
                    });
                }
                catch { }
            });
        }
    }

    [RelayCommand]
    private void BrowseFolder()
    {
        var dlg = new OpenFolderDialog
        {
            Title = "選擇批次檢測影像資料夾",
            InitialDirectory = Directory.Exists(FolderPath) ? FolderPath : AppPaths.FindWorkspaceRoot()
        };
        if (dlg.ShowDialog() == true)
            FolderPath = dlg.FolderName;
    }

    [RelayCommand]
    private void UseDefaultDatasetFolder()
    {
        if (Directory.Exists(AppPaths.DefaultDatasetImagesPath))
            FolderPath = AppPaths.DefaultDatasetImagesPath;
    }

    [RelayCommand]
    private async Task StartBatchAsync()
    {
        if (!_main.IsModelLoaded || IsRunning) return;
        if (!Directory.Exists(FolderPath))
        {
            _main.StatusBarMessage = $"資料夾不存在：{FolderPath}";
            return;
        }

        var files = Directory.GetFiles(FolderPath)
            .Where(f => ImageExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (files.Count == 0)
        {
            _main.StatusBarMessage = "資料夾內找不到影像檔案。";
            return;
        }

        _cts = new CancellationTokenSource();
        IsRunning = true;
        _discardPendingResults = false;
        _allResults.Clear();
        FilteredResults.Clear();
        SelectedResult = null;
        ProgressCurrent = 0;
        ProgressTotal = files.Count;

        var conf = _main.Settings.ConfidenceThreshold;
        var iou = _main.Settings.IouThreshold;
        var agnostic = _main.Settings.ClassAgnosticNms;
        var recipe = _main.ActiveRecipe.Clone();

        try
        {
            var token = _cts.Token;
            await Task.Run(() =>
            {
                for (int i = 0; i < files.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var path = files[i];
                    var name = Path.GetFileName(path);

                    using var mat = Cv2.ImRead(path, ImreadModes.Color);
                    if (mat.Empty()) continue;

                    var (boxes, ms) = _main.Detector.Detect(mat, conf, iou, agnostic, out var rawCandidates);
                    var res = _main.RuleEngine.Evaluate(
                        path, mat.Cols, mat.Rows, boxes, recipe,
                        _main.Detector.ModelName, conf, iou, ms);
                    res.RawDetections = rawCandidates;

                    int step = i + 1;
                    Application.Current?.Dispatcher.Invoke(() =>
                    {
                        if (_discardPendingResults) return;
                        _allResults.Add(res);
                        if (MatchesFilter(res))
                            FilteredResults.Add(res);
                        ProgressCurrent = step;
                        ProgressText = $"檢測中 ({step}/{files.Count})：{name} — {res.Status}";
                        UpdateSummary();
                    });
                }
            }, token);

            _main.ReplaceSessionResults(_allResults);
            if (FilteredResults.Count > 0)
                SelectedResult = FilteredResults[0];

            var firstNg = _allResults.FirstOrDefault(r => r.Status == InspectionStatus.NG);
            if (firstNg != null)
                _main.AlertService.TriggerNgAlert("批次檢測", firstNg, _main.Settings.EnableSoundAlert);

            ProgressText = $"已完成 {_allResults.Count} 張檢測（OK: {OkCount} / NG: {NgCount} / 合格率: {PassRate:P1}）";
            _main.StatusBarMessage = ProgressText;
        }
        catch (OperationCanceledException)
        {
            ProgressText = $"已取消（已完成 {_allResults.Count}/{files.Count} 張）";
            _main.ReplaceSessionResults(_allResults);
        }
        catch (Exception ex)
        {
            ProgressText = $"批次檢測錯誤：{ex.Message}";
        }
        finally
        {
            IsRunning = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void CancelBatch() => _cts?.Cancel();

    public void ReEvaluateWithActiveRecipe()
    {
        if (_allResults.Count == 0) return;
        foreach (var r in _allResults)
            _main.RuleEngine.ReEvaluateWithThresholds(
                r, _main.ActiveRecipe,
                _main.Settings.ConfidenceThreshold, _main.Settings.IouThreshold, _main.Settings.ClassAgnosticNms);
        ApplyFilter();
        UpdateSummary();
        if (SelectedResult != null)
            OnSelectedResultChanged(SelectedResult);
        _main.ReplaceSessionResults(_allResults);
    }

    private void ApplyFilter()
    {
        FilteredResults.Clear();
        foreach (var r in _allResults.Where(MatchesFilter))
            FilteredResults.Add(r);
    }

    private bool MatchesFilter(InspectionResult r) => SelectedFilter switch
    {
        "僅 NG" => r.Status == InspectionStatus.NG,
        "僅 OK" => r.Status == InspectionStatus.OK,
        "外觀瑕疵" => r.AnomalyTypes.Contains(AnomalyType.Defect),
        "錯件混料" => r.AnomalyTypes.Contains(AnomalyType.WrongPart),
        "數量異常" => r.AnomalyTypes.Contains(AnomalyType.CountShortage) || r.AnomalyTypes.Contains(AnomalyType.CountExcess) || r.AnomalyTypes.Contains(AnomalyType.NoPart),
        _ => true
    };

    public bool CanExportAnnotated => _allResults.Count > 0 && !IsRunning;
    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(CanExportAnnotated));

    private void UpdateSummary()
    {
        TotalCount = _allResults.Count;
        OkCount = _allResults.Count(r => r.Status == InspectionStatus.OK);
        NgCount = _allResults.Count(r => r.Status == InspectionStatus.NG);
        PassRate = TotalCount > 0 ? (double)OkCount / TotalCount : 0;
        AvgInferenceMs = TotalCount > 0 ? _allResults.Average(r => r.InferenceMs) : 0;
        OnPropertyChanged(nameof(CanExportAnnotated));
    }

    [RelayCommand]
    private async Task ExportAnnotatedImagesAsync()
    {
        if (_allResults.Count == 0 || IsRunning) return;
        var dlg = new OpenFolderDialog
        {
            Title = "選擇標示結果影像輸出資料夾"
        };
        if (dlg.ShowDialog() != true) return;

        IsRunning = true;
        ProgressTotal = _allResults.Count;
        ProgressCurrent = 0;
        try
        {
            var outDir = dlg.FolderName;
            var snapshot = _allResults.ToList();
            var progress = new Progress<(int Current, int Total, string FileName)>(p =>
            {
                ProgressCurrent = p.Current;
                ProgressText = $"儲存標示影像 ({p.Current}/{p.Total})：{p.FileName}";
            });

            int count = await Task.Run(() =>
                _main.ExportService.ExportAnnotatedBatch(snapshot, outDir, true, true, progress));
            ProgressText = $"已匯出 {count} 張標示影像至 {outDir}";
            _main.StatusBarMessage = ProgressText;
        }
        catch (Exception ex)
        {
            ProgressText = $"匯出標示影像失敗：{ex.Message}";
        }
        finally
        {
            IsRunning = false;
        }
    }
}
