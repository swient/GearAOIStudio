using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GearAOIStudio.Models;
using GearAOIStudio.Services;
using Wpf.Ui.Appearance;

namespace GearAOIStudio.ViewModels;

public partial class MainViewModel : ObservableObject, IDisposable
{
    public SettingsService SettingsService { get; } = new();
    public YoloOnnxDetector Detector { get; } = new();
    public InspectionRuleEngine RuleEngine { get; } = new();
    public ExportService ExportService { get; } = new();
    public AlertService AlertService { get; } = new();
    public EvaluationService EvaluationService { get; }

    public AppSettings Settings { get; private set; }
    public ObservableCollection<RecipeSettings> Recipes { get; } = [];
    public ObservableCollection<InspectionResult> SessionResults { get; } = [];
    public ObservableCollection<AlertRecord> AlertHistory { get; } = [];

    [ObservableProperty] private RecipeSettings _activeRecipe;
    [ObservableProperty] private string _modelStatusText = "模型尚未載入";
    [ObservableProperty] private bool _isModelLoaded;
    [ObservableProperty] private bool _isDarkTheme;
    [ObservableProperty] private int _alertCount;
    [ObservableProperty] private string _statusBarMessage = string.Empty;
    [ObservableProperty] private string _selectedPageTag = "single";

    public SingleInspectionViewModel SingleVm { get; }
    public BatchInspectionViewModel BatchVm { get; }
    public LiveCameraViewModel LiveVm { get; }
    public EvaluationViewModel EvaluationVm { get; }
    public StatisticsViewModel StatisticsVm { get; }
    public SettingsViewModel SettingsVm { get; }
    public ModelSettingsViewModel ModelVm { get; }

    public MainViewModel()
    {
        EvaluationService = new EvaluationService(Detector, RuleEngine);
        Settings = SettingsService.Load();

        foreach (var r in Settings.Recipes)
            Recipes.Add(r);

        _activeRecipe = Recipes.FirstOrDefault(r => r.Id == Settings.ActiveRecipeId)
                        ?? Recipes.FirstOrDefault()
                        ?? SettingsService.CreateBuiltInRecipes()[0];
        if (!Recipes.Contains(_activeRecipe))
            Recipes.Add(_activeRecipe);
        SyncActiveRecipeFlags(_activeRecipe);

        _isDarkTheme = Settings.IsDarkTheme;
        ApplicationThemeManager.Apply(_isDarkTheme ? ApplicationTheme.Dark : ApplicationTheme.Light);

        AlertService.AlertTriggered += OnAlertTriggered;

        TryLoadModel(Settings.ModelPath);

        SingleVm = new SingleInspectionViewModel(this);
        BatchVm = new BatchInspectionViewModel(this);
        LiveVm = new LiveCameraViewModel(this);
        EvaluationVm = new EvaluationViewModel(this);
        StatisticsVm = new StatisticsViewModel(this);
        SettingsVm = new SettingsViewModel(this);
        ModelVm = new ModelSettingsViewModel(this);
    }

    public bool TryLoadModel(string modelPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(modelPath) || !File.Exists(modelPath))
            {
                IsModelLoaded = false;
                ModelStatusText = "找不到模型檔";
                StatusBarMessage = $"找不到 ONNX 模型：{modelPath}";
                return false;
            }

            Detector.LoadModel(modelPath, Settings.UseGpu);
            Settings.ModelPath = modelPath;
            IsModelLoaded = true;
            ModelStatusText = $"{Detector.ModelName} ({Detector.InputWidth}×{Detector.InputHeight}) · {Detector.ExecutionProvider} · 類別：{string.Join(", ", Detector.ClassNames)}";
            return true;
        }
        catch (Exception ex)
        {
            IsModelLoaded = false;
            ModelStatusText = "模型載入失敗";
            StatusBarMessage = $"模型載入失敗：{ex.Message}";
            return false;
        }
    }

    public void RecordInspectionResult(InspectionResult result, string source, bool triggerAlert = true, bool includeInStatistics = true)
    {
        if (includeInStatistics)
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                SessionResults.Insert(0, result);
                while (SessionResults.Count > 2000)
                    SessionResults.RemoveAt(SessionResults.Count - 1);
                StatisticsVm.Refresh();
            });
        }

        if (triggerAlert && result.Status == InspectionStatus.NG)
        {
            AlertService.TriggerNgAlert(source, result, Settings.EnableSoundAlert);
        }
    }

    public void ReplaceSessionResults(IEnumerable<InspectionResult> results)
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            SessionResults.Clear();
            foreach (var r in results)
                SessionResults.Add(r);
            StatisticsVm.Refresh();
        });
    }

    public void SaveSettings()
    {
        Settings.ActiveRecipeId = ActiveRecipe.Id;
        Settings.Recipes = Recipes.ToList();
        SyncActiveRecipeFlags(ActiveRecipe);
        SettingsService.Save(Settings);
    }

    public void ApplySettingsAndReEvaluate(bool persist = true)
    {
        Settings.ActiveRecipeId = ActiveRecipe.Id;
        Settings.Recipes = Recipes.ToList();
        SyncActiveRecipeFlags(ActiveRecipe);
        if (persist)
            SettingsService.Save(Settings);

        SingleVm.ReEvaluateWithActiveRecipe();
        BatchVm.ReEvaluateWithActiveRecipe();
        SettingsVm?.SyncActiveState();
        StatisticsVm.Refresh();
        StatusBarMessage = $"已套用條件：{ActiveRecipe.Name}（Conf ≥ {Settings.ConfidenceThreshold:F2}, IoU={Settings.IouThreshold:F2}）";
    }

    partial void OnActiveRecipeChanged(RecipeSettings value)
    {
        if (value == null) return;
        Settings.ActiveRecipeId = value.Id;
        SyncActiveRecipeFlags(value);
        SettingsService.Save(Settings);
        SingleVm?.ReEvaluateWithActiveRecipe();
        BatchVm?.ReEvaluateWithActiveRecipe();
        EvaluationVm?.RefreshWithActiveRecipe();
        SettingsVm?.SyncActiveState();
        StatusBarMessage = $"已切換檢測配方：{value.Name}";
    }

    private void SyncActiveRecipeFlags(RecipeSettings? active)
    {
        foreach (var r in Recipes)
            r.IsActive = active != null && r.Id == active.Id;
    }

    private void OnAlertTriggered(AlertRecord record)
    {
        if (!Settings.EnableVisualAlert) return;
        Application.Current?.Dispatcher.Invoke(() =>
        {
            AlertHistory.Insert(0, record);
            while (AlertHistory.Count > 200)
                AlertHistory.RemoveAt(AlertHistory.Count - 1);
            AlertCount = AlertHistory.Count;
        });
    }

    [RelayCommand]
    private void ToggleTheme()
    {
        IsDarkTheme = !IsDarkTheme;
        Settings.IsDarkTheme = IsDarkTheme;
        SettingsService.Save(Settings);
        ApplicationThemeManager.Apply(IsDarkTheme ? ApplicationTheme.Dark : ApplicationTheme.Light);
    }

    [RelayCommand]
    private void ClearAlerts()
    {
        AlertHistory.Clear();
        AlertCount = 0;
    }

    public void Dispose()
    {
        LiveVm.StopCapture();
        Detector.Dispose();
        GC.SuppressFinalize(this);
    }
}
