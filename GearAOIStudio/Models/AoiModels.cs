using System.IO;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace GearAOIStudio.Models;

public enum InspectionStatus
{
    Pending,
    OK,
    NG
}

public enum AnomalyType
{
    None,
    NoPart,
    Defect,
    WrongPart,
    CountShortage,
    CountExcess
}

public sealed class DetectionBox
{
    public int Index { get; set; }
    public int ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public float Confidence { get; set; }
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
    public bool IsDefect { get; set; }
    public bool IsWrongPart { get; set; }

    [JsonIgnore]
    public double Width => Math.Max(0, X2 - X1);

    [JsonIgnore]
    public double Height => Math.Max(0, Y2 - Y1);

    [JsonIgnore]
    public string CoordinatesText => $"({X1:F0}, {Y1:F0}) → ({X2:F0}, {Y2:F0})";

    [JsonIgnore]
    public string BBoxText => $"({X1:F0}, {Y1:F0}, {X2:F0}, {Y2:F0})";

    [JsonIgnore]
    public string TopLeftText => $"({X1:F0}, {Y1:F0})";

    [JsonIgnore]
    public string BottomRightText => $"({X2:F0}, {Y2:F0})";

    [JsonIgnore]
    public string SizeText => $"{Width:F0} × {Height:F0}";

    [JsonIgnore]
    public string LabelWithConfidence => $"{ClassName} {Confidence:P1}";

    [JsonIgnore]
    public string FlagText => IsDefect ? "瑕疵" : IsWrongPart ? "錯件" : "正常";
}

public sealed class GroundTruthBox
{
    public int ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
}

public sealed class InspectionResult
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string FileName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public string RecipeName { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public double ConfidenceThreshold { get; set; }
    public double IouThreshold { get; set; }
    public double InferenceMs { get; set; }

    public List<DetectionBox> Detections { get; set; } = [];
    /// <summary>推論產生的全部候選框（未套用門檻與 NMS），供調整門檻時免重新推論即可重算。</summary>
    [JsonIgnore]
    public List<DetectionBox> RawDetections { get; set; } = [];
    public Dictionary<string, int> ClassCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public int TotalCount => Detections.Count;
    public int Gear13Count => ClassCounts.GetValueOrDefault("Gear13", 0);
    public int Gear14Count => ClassCounts.GetValueOrDefault("Gear14", 0);
    public int NGGearCount => ClassCounts.GetValueOrDefault("NGGear", 0);

    public InspectionStatus Status { get; set; } = InspectionStatus.Pending;
    public List<AnomalyType> AnomalyTypes { get; set; } = [];
    public List<string> FailureReasons { get; set; } = [];

    public string ReasonsSummary => FailureReasons.Count == 0
        ? "符合所有檢測條件"
        : string.Join("\n", FailureReasons);

    public string AnomalySummary => AnomalyTypes.Count == 0
        ? "無異常"
        : string.Join(", ", AnomalyTypes.Distinct().Select(FormatAnomaly));

    public string ClassCountsSummary => ClassCounts.Count == 0
        ? "無偵測目標"
        : string.Join(" / ", ClassCounts.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}: {kv.Value}"));

    public static string FormatAnomaly(AnomalyType t) => t switch
    {
        AnomalyType.None => "無異常",
        AnomalyType.Defect => "外觀瑕疵",
        AnomalyType.WrongPart => "錯件混料",
        AnomalyType.CountShortage => "數量不足",
        AnomalyType.CountExcess => "數量過多",
        AnomalyType.NoPart => "未偵測到零件",
        _ => t.ToString()
    };
}

public sealed class ClassRule
{
    public int ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public bool IsAllowed { get; set; } = true;
    public bool IsDefectClass { get; set; }
    public int MinCount { get; set; }
    public int MaxCount { get; set; } = 10;

    public ClassRule Clone() => new()
    {
        ClassId = ClassId,
        ClassName = ClassName,
        DisplayName = DisplayName,
        IsAllowed = IsAllowed,
        IsDefectClass = IsDefectClass,
        MinCount = MinCount,
        MaxCount = MaxCount
    };
}

public sealed partial class RecipeSettings : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public bool IsBuiltIn { get; set; }
    [ObservableProperty]
    [property: JsonIgnore]
    private bool _isActive;
    [ObservableProperty]
    [property: JsonIgnore]
    private bool _hasUnsavedChanges;
    [ObservableProperty]
    [property: JsonIgnore]
    private bool _isCustomized;
    public string Name { get; set; } = "標準雙齒輪組";
    public string Description { get; set; } = "每張影像應有 Gear13 × 1、Gear14 × 1，且不得出現 NGGear。";
    public bool RequireAtLeastOnePart { get; set; } = true;
    public bool EnableWrongPartDetection { get; set; } = true;
    public bool EnableDefectDetection { get; set; } = true;
    public List<ClassRule> ClassRules { get; set; } = [];

    public RecipeSettings Clone() => new()
    {
        Id = Id,
        IsBuiltIn = IsBuiltIn,
        IsActive = IsActive,
        Name = Name,
        Description = Description,
        RequireAtLeastOnePart = RequireAtLeastOnePart,
        EnableWrongPartDetection = EnableWrongPartDetection,
        EnableDefectDetection = EnableDefectDetection,
        ClassRules = ClassRules.Select(c => c.Clone()).ToList()
    };

    public void NotifyDisplayChanged()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(SummaryText));
    }

    public string SummaryText
    {
        get
        {
            var parts = new List<string>();
            foreach (var r in ClassRules.OrderBy(c => c.ClassId))
            {
                if (!r.IsAllowed)
                    parts.Add($"禁止 {r.ClassName}");
                else if (r.MinCount == r.MaxCount)
                    parts.Add($"{r.ClassName}={r.MinCount}");
                else
                    parts.Add($"{r.ClassName}: {r.MinCount}~{r.MaxCount}");
            }
            return string.Join(" | ", parts);
        }
    }
}

public sealed class AppSettings
{
    public string ModelPath { get; set; } = string.Empty;
    public bool UseGpu { get; set; } = false;
    public string DefaultDatasetPath { get; set; } = string.Empty;
    public double ConfidenceThreshold { get; set; } = 0.25;
    public double IouThreshold { get; set; } = 0.45;
    public bool ClassAgnosticNms { get; set; } = true;
    public bool EnableSoundAlert { get; set; } = true;
    public bool EnableVisualAlert { get; set; } = true;
    public bool IsDarkTheme { get; set; } = false;
    public bool AutoExportAnnotatedOnBatch { get; set; } = false;
    public string ActiveRecipeId { get; set; } = "mix-standard";
    public List<RecipeSettings> Recipes { get; set; } = [];
}

public sealed class AlertRecord
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Source { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Reasons { get; set; } = string.Empty;
    public string TimeText => Timestamp.ToString("HH:mm:ss");
}

public sealed class ChartDataPoint
{
    public string Label { get; set; } = string.Empty;
    public double Value { get; set; }
    public string DisplayValue { get; set; } = string.Empty;
    public string ColorHex { get; set; } = "#0F6CBD";
}

/// <summary>模型下拉選單項目。</summary>
public sealed record ModelOption(string Path, string DisplayName)
{
    public override string ToString() => DisplayName;
}

public static class AppPaths
{
    public static string FindWorkspaceRoot()
    {
        // 優先使用程式所在目錄（建置輸出目錄已包含 models 與 dataset）
        var baseDir = AppContext.BaseDirectory;
        if (HasDataFolders(baseDir))
            return baseDir;

        // 其次使用目前工作目錄
        var cwd = Directory.GetCurrentDirectory();
        if (HasDataFolders(cwd))
            return cwd;

        // 開發環境後備：由執行檔往上層尋找
        var dir = new DirectoryInfo(baseDir);
        for (int i = 0; i < 6 && dir != null; i++)
        {
            if (HasDataFolders(dir.FullName))
                return dir.FullName;
            dir = dir.Parent;
        }
        return baseDir;
    }

    private static bool HasDataFolders(string root)
        => Directory.Exists(Path.Combine(root, "models")) &&
           Directory.Exists(Path.Combine(root, "dataset"));

    /// <summary>models 資料夾內建模型檔名。</summary>
    private static readonly string[] BuiltInModelFileNames =
    [
        "gear_yolo11n_640_nonms_fp32_v1.0.onnx",
        "gear_yolo11n_640_nonms_fp32_v2.0.onnx"
    ];

    /// <summary>可搜尋模型檔案的資料夾：程式所在目錄優先，其次為工作區根目錄。</summary>
    private static IEnumerable<string> CandidateModelDirectories()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in new[] { AppContext.BaseDirectory, FindWorkspaceRoot() })
        {
            var dir = Path.Combine(root, "models");
            if (Directory.Exists(dir) && seen.Add(dir))
                yield return dir;
        }
    }

    /// <summary>在指定 models 資料夾中挑選預設模型（v2.0 → v1.0 → 其餘依檔名新到舊）。</summary>
    private static string? PickPreferredModel(string modelsDir)
    {
        if (!Directory.Exists(modelsDir)) return null;

        foreach (var name in BuiltInModelFileNames)
        {
            var candidate = Path.Combine(modelsDir, name);
            if (File.Exists(candidate)) return candidate;
        }

        return Directory.GetFiles(modelsDir, "*.onnx")
            .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    /// <summary>優先取得程式所在目錄下 models 資料夾中的 ONNX 模型（新版本優先）。</summary>
    public static string? FindModelInBaseDirectory()
        => PickPreferredModel(Path.Combine(AppContext.BaseDirectory, "models"));

    /// <summary>列出所有可用的 ONNX 模型（新版本排在前面），供模型下拉選單使用。</summary>
    public static List<string> GetAvailableModels()
    {
        var models = new List<string>();
        foreach (var dir in CandidateModelDirectories())
            models.AddRange(Directory.GetFiles(dir, "*.onnx"));

        return models
            .GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderByDescending(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>解析設定中的模型路徑：存在就沿用，否則用檔名到 models 資料夾重新定位，最後退回預設模型。</summary>
    public static string ResolveModelPath(string? savedPath)
    {
        if (!string.IsNullOrWhiteSpace(savedPath))
        {
            var fileName = Path.GetFileName(savedPath);
            var candidates = new[] { savedPath }
                .Concat(CandidateModelDirectories().Select(dir => Path.Combine(dir, fileName)));

            foreach (var candidate in candidates)
            {
                if (File.Exists(candidate)) return candidate;
            }
        }

        return DefaultModelPath;
    }

    public static string DefaultModelPath
    {
        get
        {
            foreach (var dir in CandidateModelDirectories())
            {
                var preferred = PickPreferredModel(dir);
                if (preferred != null) return preferred;
            }

            var modelsDir = Path.Combine(FindWorkspaceRoot(), "models");
            return Path.Combine(modelsDir, BuiltInModelFileNames[0]);
        }
    }

    public static string DefaultDatasetImagesPath
    {
        get
        {
            var root = FindWorkspaceRoot();
            return Path.Combine(root, "dataset", "images");
        }
    }

    public static string DefaultDatasetLabelsPath
    {
        get
        {
            var root = FindWorkspaceRoot();
            return Path.Combine(root, "dataset", "labels");
        }
    }

    public static string SettingsFilePath
    {
        get
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "GearAOIStudio");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "aoi_settings.json");
        }
    }
}
