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
    [ObservableProperty] private bool _useGpu;
    [ObservableProperty] private double _confidenceThreshold = 0.25;
    [ObservableProperty] private double _iouThreshold = 0.45;
    [ObservableProperty] private bool _classAgnosticNms = true;
    [ObservableProperty] private bool _enableSoundAlert = true;
    [ObservableProperty] private bool _enableVisualAlert = true;

    public bool IsGpuAvailable => YoloOnnxDetector.IsGpuAvailable;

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
    }

    partial void OnModelPathChanged(string value) => ApplyChange(reloadModel: true);
    partial void OnUseGpuChanged(bool value) => ApplyChange(reloadModel: true);
    partial void OnConfidenceThresholdChanged(double value) => ApplyChange(reloadModel: false);
    partial void OnIouThresholdChanged(double value) => ApplyChange(reloadModel: false);
    partial void OnClassAgnosticNmsChanged(bool value) => ApplyChange(reloadModel: false);
    partial void OnEnableSoundAlertChanged(bool value) => ApplyChange(reloadModel: false);
    partial void OnEnableVisualAlertChanged(bool value) => ApplyChange(reloadModel: false);

    private void ApplyChange(bool reloadModel)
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
