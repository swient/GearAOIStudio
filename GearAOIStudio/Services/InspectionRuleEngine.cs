using GearAOIStudio.Models;

namespace GearAOIStudio.Services;

public sealed class InspectionRuleEngine
{
    public InspectionResult Evaluate(
        string filePath,
        int imageWidth,
        int imageHeight,
        List<DetectionBox> detections,
        RecipeSettings recipe,
        string modelName,
        double confidenceThreshold,
        double iouThreshold,
        double inferenceMs)
    {
        var result = new InspectionResult
        {
            Timestamp = DateTime.Now,
            FilePath = filePath,
            FileName = string.IsNullOrEmpty(filePath) ? "Camera_Frame" : System.IO.Path.GetFileName(filePath),
            ImageWidth = imageWidth,
            ImageHeight = imageHeight,
            RecipeName = recipe.Name,
            ModelName = modelName,
            ConfidenceThreshold = confidenceThreshold,
            IouThreshold = iouThreshold,
            InferenceMs = inferenceMs,
            Detections = detections
        };

        // Ensure all known classes exist in ClassCounts (with 0 default)
        foreach (var rule in recipe.ClassRules)
        {
            result.ClassCounts[rule.ClassName] = 0;
        }

        foreach (var box in detections)
        {
            box.IsDefect = false;
            box.IsWrongPart = false;
            result.ClassCounts[box.ClassName] = result.ClassCounts.GetValueOrDefault(box.ClassName, 0) + 1;
        }

        var (status, anomalies, reasons) = EvaluateCountsAndFlags(result.ClassCounts, detections, recipe);
        result.Status = status;
        result.AnomalyTypes = anomalies;
        result.FailureReasons = reasons;
        return result;
    }

    /// <summary>套用新的信心門檻、IoU 與 NMS 設定，以既有候選框重新計算結果（無需重新推論）。</summary>
    public void ReEvaluateWithThresholds(
        InspectionResult result,
        RecipeSettings recipe,
        double confidenceThreshold,
        double iouThreshold,
        bool classAgnosticNms)
    {
        var source = result.RawDetections.Count > 0 ? result.RawDetections : result.Detections;
        var filtered = source.Where(d => d.Confidence >= confidenceThreshold).ToList();
        var finalBoxes = YoloOnnxDetector.ApplyNms(filtered, iouThreshold, classAgnosticNms);
        for (int i = 0; i < finalBoxes.Count; i++)
            finalBoxes[i].Index = i + 1;

        result.Detections = finalBoxes;
        result.ConfidenceThreshold = confidenceThreshold;
        result.IouThreshold = iouThreshold;

        result.ClassCounts.Clear();
        foreach (var rule in recipe.ClassRules)
            result.ClassCounts[rule.ClassName] = 0;
        foreach (var box in finalBoxes)
            result.ClassCounts[box.ClassName] = result.ClassCounts.GetValueOrDefault(box.ClassName, 0) + 1;

        ReEvaluate(result, recipe);
    }

    public void ReEvaluate(InspectionResult result, RecipeSettings recipe)
    {
        result.RecipeName = recipe.Name;
        foreach (var rule in recipe.ClassRules)
        {
            result.ClassCounts.TryAdd(rule.ClassName, 0);
        }
        foreach (var box in result.Detections)
        {
            box.IsDefect = false;
            box.IsWrongPart = false;
        }

        var (status, anomalies, reasons) = EvaluateCountsAndFlags(result.ClassCounts, result.Detections, recipe);
        result.Status = status;
        result.AnomalyTypes = anomalies;
        result.FailureReasons = reasons;
    }

    public (InspectionStatus Status, List<AnomalyType> Anomalies, List<string> Reasons) EvaluateCountsAndFlags(
        Dictionary<string, int> classCounts,
        List<DetectionBox>? detections,
        RecipeSettings recipe)
    {
        var anomalies = new List<AnomalyType>();
        var reasons = new List<string>();
        int totalCount = classCounts.Values.Sum();

        // Check empty image
        if (recipe.RequireAtLeastOnePart && totalCount == 0)
        {
            anomalies.Add(AnomalyType.NoPart);
            reasons.Add("未偵測到任何齒輪零件");
        }

        // Per-class rules
        var ruleMap = recipe.ClassRules.ToDictionary(r => r.ClassName, StringComparer.OrdinalIgnoreCase);

        foreach (var rule in recipe.ClassRules.OrderBy(r => r.ClassId))
        {
            int count = classCounts.GetValueOrDefault(rule.ClassName, 0);

            if (rule.IsDefectClass)
            {
                if (recipe.EnableDefectDetection && count > 0)
                {
                    anomalies.Add(AnomalyType.Defect);
                    reasons.Add($"外觀瑕疵：偵測到 {rule.ClassName} × {count}");
                    if (detections != null)
                    {
                        foreach (var b in detections.Where(d => d.ClassName.Equals(rule.ClassName, StringComparison.OrdinalIgnoreCase)))
                            b.IsDefect = true;
                    }
                }
                continue;
            }

            if (!rule.IsAllowed)
            {
                if (recipe.EnableWrongPartDetection && count > 0)
                {
                    anomalies.Add(AnomalyType.WrongPart);
                    reasons.Add($"錯件混料：出現不允許的類別 {rule.ClassName} × {count}");
                    if (detections != null)
                    {
                        foreach (var b in detections.Where(d => d.ClassName.Equals(rule.ClassName, StringComparison.OrdinalIgnoreCase)))
                            b.IsWrongPart = true;
                    }
                }
                continue;
            }

            // Allowed normal class count check
            if (count < rule.MinCount)
            {
                anomalies.Add(AnomalyType.CountShortage);
                reasons.Add($"{rule.ClassName} 數量不足：實測 {count}（標準最少 {rule.MinCount}）");
            }
            else if (count > rule.MaxCount)
            {
                anomalies.Add(AnomalyType.CountExcess);
                reasons.Add($"{rule.ClassName} 數量過多：實測 {count}（標準最多 {rule.MaxCount}）");
            }
        }

        // Handle any unknown classes not defined in recipe
        foreach (var kv in classCounts.Where(k => k.Value > 0 && !ruleMap.ContainsKey(k.Key)))
        {
            if (recipe.EnableWrongPartDetection)
            {
                anomalies.Add(AnomalyType.WrongPart);
                reasons.Add($"錯件混料：出現未定義類別 {kv.Key} × {kv.Value}");
                if (detections != null)
                {
                    foreach (var b in detections.Where(d => d.ClassName.Equals(kv.Key, StringComparison.OrdinalIgnoreCase)))
                        b.IsWrongPart = true;
                }
            }
        }

        var status = reasons.Count == 0 ? InspectionStatus.OK : InspectionStatus.NG;
        return (status, anomalies.Distinct().ToList(), reasons);
    }
}
