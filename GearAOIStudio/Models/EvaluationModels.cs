namespace GearAOIStudio.Models;

public sealed class ClassEvaluationMetrics
{
    public int ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public int GroundTruthCount { get; set; }
    public int PredictedCount { get; set; }
    public int TruePositives { get; set; }
    public int FalsePositives { get; set; }
    public int FalseNegatives { get; set; }
    public double Precision { get; set; }
    public double Recall { get; set; }
    public double F1Score { get; set; }
    public double Ap50 { get; set; }
    public double Ap50To95 { get; set; }
    public int ExactCountImages { get; set; }
    public int TotalImages { get; set; }
    public double ClassCountAccuracy => TotalImages > 0 ? (double)ExactCountImages / TotalImages : 0;
}

public sealed class MisjudgedCase
{
    public string FileName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Expected { get; set; } = string.Empty;
    public string Actual { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;

    /// <summary>誤差框是否為人工標註 (FN)；false 代表模型預測框 (FP)。</summary>
    public bool IsGroundTruth { get; set; }
    public double X1 { get; set; }
    public double Y1 { get; set; }
    public double X2 { get; set; }
    public double Y2 { get; set; }
    public bool HasBox => X2 > X1 && Y2 > Y1;
}

public sealed class ImageEvaluationRow
{
    public string FileName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public InspectionResult Result { get; set; } = new();
    public Dictionary<string, int> GtClassCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public int GtTotalCount => GtClassCounts.Values.Sum();
    public bool IsTotalCountExact { get; set; }
    public InspectionStatus ExpectedStatus { get; set; }
    public List<string> ExpectedReasons { get; set; } = [];
    public bool IsJudgmentCorrect => Result.Status == ExpectedStatus;
    public bool HasGtWrongPart { get; set; }
    public bool HasPredWrongPart { get; set; }
    public bool HasGtDefect { get; set; }
    public bool HasPredDefect { get; set; }
    public int FalsePositives { get; set; }
    public int FalseNegatives { get; set; }
}

public sealed class CachedEvalImage
{
    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public int Width { get; set; }
    public int Height { get; set; }
    public bool HasLabel { get; set; }
    public double InferMs { get; set; }
    public List<DetectionBox> RawCandidates { get; set; } = [];
    public List<GroundTruthBox> GtBoxes { get; set; } = [];
}

public sealed class CachedEvalDataset
{
    public string DatasetPath { get; set; } = string.Empty;
    public string LabelsFolder { get; set; } = string.Empty;
    public string ModelName { get; set; } = string.Empty;
    public List<string> ClassNames { get; set; } = [];
    public List<CachedEvalImage> Images { get; set; } = [];
}

public sealed class ConfusionMatrixData
{
    public List<string> Labels { get; set; } = [];
    public string BackgroundLabel { get; set; } = "背景/未檢出";
    /// <summary>列=實際類別，欄=預測類別；最後一列/欄為背景。</summary>
    public List<int[]> Cells { get; set; } = [];
}

public sealed class ConfusionMatrixCell
{
    public string Text { get; set; } = string.Empty;
    public System.Windows.Media.Brush Background { get; set; } = System.Windows.Media.Brushes.Transparent;
    public System.Windows.Media.Brush Foreground { get; set; } = System.Windows.Media.Brushes.Gray;
    public bool IsHeader { get; set; }
}

public sealed class ConfusionMatrixRow
{
    public List<ConfusionMatrixCell> Cells { get; set; } = [];
}

public sealed class EvaluationSummary
{
    public DateTime EvaluatedAt { get; set; } = DateTime.Now;
    public string ModelName { get; set; } = string.Empty;
    public string RecipeName { get; set; } = string.Empty;
    public string DatasetPath { get; set; } = string.Empty;
    public double ConfidenceThreshold { get; set; }
    public double IouThreshold { get; set; }
    public int TotalImages { get; set; }
    public int EvaluatedLabels { get; set; }
    public double MeanInferenceMs { get; set; }

    // F01 Overall Detection Metrics
    public double Precision { get; set; }
    public double Recall { get; set; }
    public double F1Score { get; set; }
    public double Map50 { get; set; }
    public double Map50To95 { get; set; }

    // F04 Counting Metrics
    public int ExactTotalCountImages { get; set; }
    public double TotalCountAccuracy => TotalImages > 0 ? (double)ExactTotalCountImages / TotalImages : 0;

    // F09 Wrong Part Accuracy
    public int WrongPartCorrectImages { get; set; }
    public double WrongPartAccuracy => TotalImages > 0 ? (double)WrongPartCorrectImages / TotalImages : 0;
    public int GtWrongPartImages { get; set; }
    /// <summary>GT 判定有錯件且模型也判定有錯件的影像數。</summary>
    public int WrongPartDetectedImages { get; set; }
    /// <summary>錯件命中率：只看 GT 有錯件的影像，模型是否也能判定出錯件。</summary>
    public double WrongPartHitRate => GtWrongPartImages > 0 ? (double)WrongPartDetectedImages / GtWrongPartImages : 0;

    // F13 Defect Class Metrics
    public ClassEvaluationMetrics? DefectMetrics { get; set; }

    // F15 Defect Judgment Accuracy
    public int DefectCorrectImages { get; set; }
    public double DefectAccuracy => TotalImages > 0 ? (double)DefectCorrectImages / TotalImages : 0;
    public int GtDefectImages { get; set; }
    /// <summary>GT 判定有瑕疵且模型也判定有瑕疵的影像數。</summary>
    public int DefectDetectedImages { get; set; }
    /// <summary>瑕疵命中率：只看 GT 有瑕疵的影像，模型是否也能判定出瑕疵。</summary>
    public double DefectHitRate => GtDefectImages > 0 ? (double)DefectDetectedImages / GtDefectImages : 0;

    // F14 OK/NG Judgment Accuracy
    public int CorrectJudgmentImages { get; set; }
    public double JudgmentAccuracy => TotalImages > 0 ? (double)CorrectJudgmentImages / TotalImages : 0;

    // Per-class breakdown
    public List<ClassEvaluationMetrics> ClassMetrics { get; set; } = [];
    public List<ImageEvaluationRow> ImageRows { get; set; } = [];
    public List<MisjudgedCase> DefectMissedCases { get; set; } = [];
    public List<MisjudgedCase> MisjudgedCases { get; set; } = [];
    public List<MisjudgedCase> DetectionErrors { get; set; } = [];
    public ConfusionMatrixData? ConfusionMatrix { get; set; }
    public CachedEvalDataset? CachedDataset { get; set; }
}
