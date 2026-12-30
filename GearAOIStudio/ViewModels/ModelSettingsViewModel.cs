using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GearAOIStudio.Models;
using GearAOIStudio.Services;
using Microsoft.Win32;

namespace GearAOIStudio.ViewModels;

public partial class ModelSettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private bool _initializing = true;

    [ObservableProperty] private string _modelPath = string.Empty;
    [ObservableProperty] private ModelOption? _selectedModel;
    [ObservableProperty] private bool _isCustomModel;
    [ObservableProperty] private string _customModelName = string.Empty;
    [ObservableProperty] private bool _useGpu;
    [ObservableProperty] private double _confidenceThreshold = 0.25;
    [ObservableProperty] private double _iouThreshold = 0.45;
    [ObservableProperty] private bool _classAgnosticNms = true;
    [ObservableProperty] private bool _enableSoundAlert = true;
    [ObservableProperty] private bool _enableVisualAlert = true;

    public bool IsGpuAvailable => YoloOnnxDetector.IsGpuAvailable;

    /// <summary>models 資料夾內可切換的模型。</summary>
    public List<ModelOption> AvailableModels { get; } = [];

    public ModelSettingsViewModel(MainViewModel main)
    {
        _main = main;
        ModelPath = _main.Settings.ModelPath;
        UseGpu = _main.Settings.UseGpu && IsGpuAvailable;
        ConfidenceThreshold = _main.Settings.ConfidenceThreshold;
        IouThreshold = _main.Settings.IouThreshold;
        ClassAgnosticNms = _main.Settings.ClassAgnosticNms;
        EnableSoundAlert = _main.Settings.EnableSoundAlert;
        EnableVisualAlert = _main.Settings.EnableVisualAlert;
        _initializing = false;

        RefreshAvailableModels();
    }

    partial void OnModelPathChanged(string value)
    {
        SyncSelectedModel();
        ApplyChange(reloadModel: true, modelSwitched: true);
    }

    partial void OnSelectedModelChanged(ModelOption? value)
    {
        if (_initializing || value == null) return;
        if (!string.Equals(value.Path, ModelPath, StringComparison.OrdinalIgnoreCase))
            ModelPath = value.Path;
    }

    partial void OnUseGpuChanged(bool value) => ApplyChange(reloadModel: true);
    partial void OnConfidenceThresholdChanged(double value) => ApplyChange(reloadModel: false);
    partial void OnIouThresholdChanged(double value) => ApplyChange(reloadModel: false);
    partial void OnClassAgnosticNmsChanged(bool value) => ApplyChange(reloadModel: false);
    partial void OnEnableSoundAlertChanged(bool value) => ApplyChange(reloadModel: false);
    partial void OnEnableVisualAlertChanged(bool value) => ApplyChange(reloadModel: false);

    /// <summary>重新掃描 models 資料夾，建立可切換的模型版本清單。</summary>
    private void RefreshAvailableModels()
    {
        AvailableModels.Clear();
        foreach (var path in AppPaths.GetAvailableModels())
            AvailableModels.Add(new ModelOption(path, Path.GetFileName(path)));

        SyncSelectedModel();
    }

    private void SyncSelectedModel()
    {
        if (string.IsNullOrWhiteSpace(ModelPath)) return;

        // 使用「選擇模型」載入的自訂檔案不在清單內：僅顯示目前檔名，不寫入模型版本清單
        var match = AvailableModels.FirstOrDefault(
            m => string.Equals(m.Path, ModelPath, StringComparison.OrdinalIgnoreCase));

        IsCustomModel = match == null;
        CustomModelName = match == null ? Path.GetFileName(ModelPath) : string.Empty;

        if (!ReferenceEquals(match, SelectedModel))
            SelectedModel = match;
    }

    private void ApplyChange(bool reloadModel, bool modelSwitched = false)
    {
        if (_initializing) return;

        _main.Settings.UseGpu = UseGpu && IsGpuAvailable;
        _main.Settings.ConfidenceThreshold = Math.Clamp(ConfidenceThreshold, 0.01, 0.99);
        _main.Settings.IouThreshold = Math.Clamp(IouThreshold, 0.05, 0.95);
        _main.Settings.ClassAgnosticNms = ClassAgnosticNms;
        _main.Settings.EnableSoundAlert = EnableSoundAlert;
        _main.Settings.EnableVisualAlert = EnableVisualAlert;

        if (reloadModel && !_main.TryLoadModel(ModelPath))
        {
            _main.StatusBarMessage = "模型載入失敗，請確認是否為有效的 YOLOv8/11 ONNX 模型。";
            return;
        }

        if (modelSwitched)
        {
            // 切換模型後不自動重新評估，僅儲存設定並清除既有檢測與評估資訊
            _main.SaveSettings();
            _main.BatchVm.ClearInspectionResults();
            _main.SingleVm.ClearInspection();
            _main.LiveVm.ClearInspection();
            _main.EvaluationVm.ClearEvaluation();
            _main.StatusBarMessage =
                $"已切換模型：{_main.Detector.ModelName}（{_main.Detector.ExecutionProvider}），" +
                "檢測與評估資訊已清除，請重新執行檢測與評估。";
            return;
        }

        _main.ApplySettingsAndReEvaluate();
        _main.EvaluationVm.RefreshFromCache();
        _main.StatusBarMessage =
            $"推論設定已套用並重新判定：{_main.Detector.ExecutionProvider}（Conf ≥ {_main.Settings.ConfidenceThreshold:F2}, IoU={_main.Settings.IouThreshold:F2}）";
    }

    [RelayCommand]
    private void BrowseModelFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = "選擇 YOLO ONNX 模型檔",
            Filter = "ONNX 模型|*.onnx|所有檔案|*.*",
            InitialDirectory = Path.GetDirectoryName(ModelPath) is string d && Directory.Exists(d)
                ? d
                : Path.Combine(AppPaths.FindWorkspaceRoot(), "models")
        };
        if (dlg.ShowDialog() == true)
            ModelPath = dlg.FileName;
    }
}
