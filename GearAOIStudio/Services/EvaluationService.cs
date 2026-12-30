using System.Globalization;
using System.IO;
using GearAOIStudio.Models;
using OpenCvSharp;

namespace GearAOIStudio.Services;

public sealed class EvaluationService
{
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".webp"];
    private static readonly double[] CocoIouThresholds =
        Enumerable.Range(0, 10).Select(i => 0.50 + i * 0.05).ToArray();

    private readonly YoloOnnxDetector _detector;
    private readonly InspectionRuleEngine _ruleEngine;

    public EvaluationService(YoloOnnxDetector detector, InspectionRuleEngine ruleEngine)
    {
        _detector = detector;
        _ruleEngine = ruleEngine;
    }

    public EvaluationSummary EvaluateDataset(
        string imagesFolder,
        string labelsFolder,
        RecipeSettings recipe,
        double confidenceThreshold,
        double iouThreshold,
        bool classAgnosticNms,
        IProgress<(int Current, int Total, string FileName)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(imagesFolder))
            throw new DirectoryNotFoundException($"找不到影像資料夾：{imagesFolder}");

        var imageFiles = Directory.GetFiles(imagesFolder)
            .Where(f => ImageExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return EvaluateInternal(imageFiles, labelsFolder, imagesFolder, recipe,
            confidenceThreshold, iouThreshold, classAgnosticNms, progress, cancellationToken, cached: null);
    }

    /// <summary>使用上次評估快取的候選框，依新配方與推論參數重新計算完整報告（不重新推論）。</summary>
    public EvaluationSummary? ReEvaluateWithParameters(
        EvaluationSummary previous,
        RecipeSettings recipe,
        double confidenceThreshold,
        double iouThreshold,
        bool classAgnosticNms,
        CancellationToken cancellationToken = default)
    {
        var cached = previous.CachedDataset;
        if (cached == null || cached.Images.Count == 0) return null;
        if (!string.Equals(cached.ModelName, _detector.ModelName, StringComparison.Ordinal)) return null;

        return EvaluateInternal(null, cached.LabelsFolder, cached.DatasetPath, recipe,
            confidenceThreshold, iouThreshold, classAgnosticNms, null, cancellationToken, cached);
    }

    private EvaluationSummary EvaluateInternal(
        List<string>? imageFiles,
        string labelsFolder,
        string imagesFolder,
        RecipeSettings recipe,
        double confidenceThreshold,
        double iouThreshold,
        bool classAgnosticNms,
        IProgress<(int Current, int Total, string FileName)>? progress,
        CancellationToken cancellationToken,
        CachedEvalDataset? cached)
    {
        var classNames = cached?.ClassNames is { Count: > 0 } cachedClasses
            ? cachedClasses.ToList()
            : _detector.ClassNames.ToList();
        if (classNames.Count == 0)
            classNames = ["Gear13", "Gear14", "NGGear"];

        int imageCount = cached?.Images.Count ?? imageFiles!.Count;
        var cache = cached ?? new CachedEvalDataset
        {
            DatasetPath = imagesFolder,
            LabelsFolder = labelsFolder,
            ModelName = _detector.ModelName,
            ClassNames = classNames.ToList()
        };

        var summary = new EvaluationSummary
        {
            EvaluatedAt = DateTime.Now,
            ModelName = _detector.ModelName,
            RecipeName = recipe.Name,
            DatasetPath = imagesFolder,
            ConfidenceThreshold = confidenceThreshold,
            IouThreshold = iouThreshold,
            TotalImages = imageCount,
            CachedDataset = cache
        };

        // Store per-class predictions for PR/mAP calculation (low conf = 0.001)
        // 混淆矩陣（列=實際類別，欄=預測類別，最後一列/欄為背景）
        int cmSize = classNames.Count + 1;
        int cmBg = classNames.Count;
        var cmCells = new int[cmSize, cmSize];

        var apPredsByClass = new Dictionary<int, List<(int ImgIdx, float Conf, DetectionBox Box)>>();
        var gtByImgAndClass = new Dictionary<(int ImgIdx, int ClassId), List<GroundTruthBox>>();
        var totalGtByClass = new Dictionary<int, int>();

        for (int c = 0; c < classNames.Count; c++)
        {
            apPredsByClass[c] = [];
            totalGtByClass[c] = 0;
        }

        // Operational metrics at user's chosen confidence threshold
        var opTp = new Dictionary<int, int>();
        var opFp = new Dictionary<int, int>();
        var opFn = new Dictionary<int, int>();
        var opPredCount = new Dictionary<int, int>();
        var opExactCountImg = new Dictionary<int, int>();
        for (int c = 0; c < classNames.Count; c++)
        {
            opTp[c] = 0;
            opFp[c] = 0;
            opFn[c] = 0;
            opPredCount[c] = 0;
            opExactCountImg[c] = 0;
        }

        double totalInferMs = 0;

        for (int idx = 0; idx < imageCount; idx++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            CachedEvalImage image;
            if (cached != null)
            {
                image = cached.Images[idx];
            }
            else
            {
                var imgPath0 = imageFiles![idx];
                var fileName0 = Path.GetFileName(imgPath0);
                progress?.Report((idx + 1, imageCount, fileName0));

                using var mat = Cv2.ImRead(imgPath0, ImreadModes.Color);
                if (mat.Empty()) continue;

                // Load ground truth labels (YOLO normalized format)
                var labelPath0 = Path.Combine(labelsFolder, Path.GetFileNameWithoutExtension(imgPath0) + ".txt");
                bool hasLabel0 = File.Exists(labelPath0);
                var gt0 = hasLabel0 ? LoadYoloLabels(labelPath0, mat.Cols, mat.Rows, classNames) : [];

                var (_, inferMs0) = _detector.Detect(mat, 0.001, iouThreshold, classAgnosticNms, out var raw0);

                image = new CachedEvalImage
                {
                    FilePath = imgPath0,
                    FileName = fileName0,
                    Width = mat.Cols,
                    Height = mat.Rows,
                    HasLabel = hasLabel0,
                    InferMs = inferMs0,
                    RawCandidates = raw0,
                    GtBoxes = gt0
                };
                cache.Images.Add(image);
            }

            progress?.Report((idx + 1, imageCount, image.FileName));

            var imgPath = image.FilePath;
            var fileName = image.FileName;
            var gtBoxes = image.GtBoxes;
            if (image.HasLabel)
                summary.EvaluatedLabels++;

            foreach (var gt in gtBoxes)
            {
                var key = (idx, gt.ClassId);
                if (!gtByImgAndClass.TryGetValue(key, out var list))
                {
                    list = [];
                    gtByImgAndClass[key] = list;
                }
                list.Add(gt);
                totalGtByClass[gt.ClassId] = totalGtByClass.GetValueOrDefault(gt.ClassId, 0) + 1;
            }

            // 1. Low-confidence pass for true AP/mAP curve
            var allPreds = ApplyThresholdAndNms(image.RawCandidates, 0.001, iouThreshold, classAgnosticNms);
            totalInferMs += image.InferMs;

            foreach (var p in allPreds)
            {
                if (!apPredsByClass.ContainsKey(p.ClassId))
                    apPredsByClass[p.ClassId] = [];
                apPredsByClass[p.ClassId].Add((idx, p.Confidence, p));
            }

            // 2. Filter operational predictions at user's threshold
            var opPreds = ApplyThresholdAndNms(image.RawCandidates, confidenceThreshold, iouThreshold, classAgnosticNms);

            var result = _ruleEngine.Evaluate(
                imgPath, image.Width, image.Height, opPreds, recipe,
                _detector.ModelName, confidenceThreshold, iouThreshold, image.InferMs);

            // Ground truth class counts & expected OK/NG status
            var gtCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var cn in classNames) gtCounts[cn] = 0;
            foreach (var gt in gtBoxes)
                gtCounts[gt.ClassName] = gtCounts.GetValueOrDefault(gt.ClassName, 0) + 1;

            var (expStatus, expAnomalies, expReasons) =
                _ruleEngine.EvaluateCountsAndFlags(gtCounts, null, recipe);

            // Match operational predictions vs GT at IoU >= 0.50
            var matchedGt = new HashSet<int>();
            int imgFp = 0;
            var imgErrorDetails = new List<string>();

            foreach (var pred in opPreds.OrderByDescending(p => p.Confidence))
            {
                opPredCount[pred.ClassId] = opPredCount.GetValueOrDefault(pred.ClassId, 0) + 1;
                double bestIou = 0;
                int bestJ = -1;

                for (int j = 0; j < gtBoxes.Count; j++)
                {
                    if (matchedGt.Contains(j) || gtBoxes[j].ClassId != pred.ClassId) continue;
                    double iou = YoloOnnxDetector.ComputeIoU(
                        pred.X1, pred.Y1, pred.X2, pred.Y2,
                        gtBoxes[j].X1, gtBoxes[j].Y1, gtBoxes[j].X2, gtBoxes[j].Y2);
                    if (iou > bestIou)
                    {
                        bestIou = iou;
                        bestJ = j;
                    }
                }

                if (bestIou >= 0.50 && bestJ >= 0)
                {
                    matchedGt.Add(bestJ);
                    opTp[pred.ClassId] = opTp.GetValueOrDefault(pred.ClassId, 0) + 1;
                }
                else
                {
                    imgFp++;
                    opFp[pred.ClassId] = opFp.GetValueOrDefault(pred.ClassId, 0) + 1;
                    imgErrorDetails.Add($"誤檢 {pred.ClassName}");

                    // 找出此誤檢框重疊的實際標註：若為他類別則屬類別混淆，否則為背景誤檢
                    var overlapGt = gtBoxes
                        .Select(g => (Gt: g, Iou: YoloOnnxDetector.ComputeIoU(
                            pred.X1, pred.Y1, pred.X2, pred.Y2,
                            g.X1, g.Y1, g.X2, g.Y2)))
                        .OrderByDescending(x => x.Iou)
                        .FirstOrDefault();
                    string expectedText = overlapGt.Gt != null && overlapGt.Iou >= 0.50
                        ? overlapGt.Gt.ClassName
                        : "背景（無標註目標）";
                    string fpReason = overlapGt.Gt != null && overlapGt.Iou >= 0.50
                        ? $"框重疊實際標註 {overlapGt.Gt.ClassName} (IoU={overlapGt.Iou:F2})，判定為 {pred.ClassName}"
                        : $"在 {pred.CoordinatesText} 產生背景誤檢";

                    summary.DetectionErrors.Add(new MisjudgedCase
                    {
                        FileName = fileName,
                        FilePath = imgPath,
                        Category = "FP 誤檢",
                        Expected = expectedText,
                        Actual = $"{pred.ClassName} ({pred.Confidence:P1})",
                        Reason = fpReason,
                        IsGroundTruth = false,
                        X1 = pred.X1,
                        Y1 = pred.Y1,
                        X2 = pred.X2,
                        Y2 = pred.Y2
                    });
                }
            }

            // 混淆矩陣：GT 與預測框以 IoU ≥ 0.50 做最佳配對（允許跨類別）
            var cmUsedPred = new bool[opPreds.Count];
            for (int j = 0; j < gtBoxes.Count; j++)
            {
                var gt = gtBoxes[j];
                if (gt.ClassId < 0 || gt.ClassId >= classNames.Count) continue;

                double bestIou = 0;
                int bestI = -1;
                for (int i = 0; i < opPreds.Count; i++)
                {
                    if (cmUsedPred[i]) continue;
                    double iou = YoloOnnxDetector.ComputeIoU(
                        opPreds[i].X1, opPreds[i].Y1, opPreds[i].X2, opPreds[i].Y2,
                        gt.X1, gt.Y1, gt.X2, gt.Y2);
                    if (iou > bestIou)
                    {
                        bestIou = iou;
                        bestI = i;
                    }
                }

                if (bestI >= 0 && bestIou >= 0.50)
                {
                    cmUsedPred[bestI] = true;
                    int predClass = opPreds[bestI].ClassId;
                    if (predClass >= 0 && predClass < classNames.Count)
                        cmCells[gt.ClassId, predClass]++;
                    else
                        cmCells[gt.ClassId, cmBg]++;
                }
                else
                {
                    cmCells[gt.ClassId, cmBg]++;
                }
            }
            for (int i = 0; i < opPreds.Count; i++)
            {
                if (cmUsedPred[i]) continue;
                int predClass = opPreds[i].ClassId;
                if (predClass >= 0 && predClass < classNames.Count)
                    cmCells[cmBg, predClass]++;
            }

            int imgFn = 0;
            for (int j = 0; j < gtBoxes.Count; j++)
            {
                if (matchedGt.Contains(j)) continue;
                var gt = gtBoxes[j];
                imgFn++;
                opFn[gt.ClassId] = opFn.GetValueOrDefault(gt.ClassId, 0) + 1;
                imgErrorDetails.Add($"漏檢 {gt.ClassName}");

                // 檢查是否有其他類別預測框重疊此標註（誤分類）或完全無框
                var fnOverlap = opPreds
                    .Select(p => (Pred: p, Iou: YoloOnnxDetector.ComputeIoU(
                        p.X1, p.Y1, p.X2, p.Y2, gt.X1, gt.Y1, gt.X2, gt.Y2)))
                    .OrderByDescending(x => x.Iou)
                    .FirstOrDefault();
                string fnActualText = fnOverlap.Pred != null && fnOverlap.Iou >= 0.40
                    ? $"{fnOverlap.Pred.ClassName} ({fnOverlap.Pred.Confidence:P1})"
                    : "未偵測到（無重疊框）";

                var errCase = new MisjudgedCase
                {
                    FileName = fileName,
                    FilePath = imgPath,
                    Category = "FN 漏檢",
                    Expected = gt.ClassName,
                    Actual = fnActualText,
                    Reason = $"標註框 ({gt.X1:F0},{gt.Y1:F0})→({gt.X2:F0},{gt.Y2:F0}) 未被正確檢出",
                    IsGroundTruth = true,
                    X1 = gt.X1,
                    Y1 = gt.Y1,
                    X2 = gt.X2,
                    Y2 = gt.Y2
                };
                summary.DetectionErrors.Add(errCase);

                var gtRule = recipe.ClassRules.FirstOrDefault(r =>
                    r.ClassName.Equals(gt.ClassName, StringComparison.OrdinalIgnoreCase));
                if (gtRule?.IsDefectClass == true || gt.ClassName.Contains("NG", StringComparison.OrdinalIgnoreCase))
                {
                    // Check if model predicted another class at the same location
                    var overlapPred = opPreds
                        .Select(p => (p, iou: YoloOnnxDetector.ComputeIoU(p.X1, p.Y1, p.X2, p.Y2, gt.X1, gt.Y1, gt.X2, gt.Y2)))
                        .OrderByDescending(x => x.iou)
                        .FirstOrDefault();

                    string actualText = overlapPred.p != null && overlapPred.iou >= 0.4
                        ? $"誤分類為 {overlapPred.p.ClassName} (信心 {overlapPred.p.Confidence:P1}, IoU={overlapPred.iou:F2})"
                        : "完全漏檢（無重疊框）";

                    summary.DefectMissedCases.Add(new MisjudgedCase
                    {
                        FileName = fileName,
                        FilePath = imgPath,
                        Category = "瑕疵漏檢",
                        Expected = gt.ClassName,
                        Actual = actualText,
                        Reason = $"門檻 Conf={confidenceThreshold:F2} 下未能正確檢出 {gt.ClassName}；請確認瑕疵樣本數或降低單類門檻/重新訓練模型。"
                    });
                }
            }

            // Counting accuracy (F04 & F05)
            bool exactTotal = opPreds.Count == gtBoxes.Count;
            if (exactTotal) summary.ExactTotalCountImages++;

            for (int c = 0; c < classNames.Count; c++)
            {
                string cn = classNames[c];
                int pCnt = result.ClassCounts.GetValueOrDefault(cn, 0);
                int gCnt = gtCounts.GetValueOrDefault(cn, 0);
                if (pCnt == gCnt)
                    opExactCountImg[c]++;
            }

            // Wrong-part & Defect flags
            bool hasGtWrong = expAnomalies.Contains(AnomalyType.WrongPart);
            bool hasPredWrong = result.AnomalyTypes.Contains(AnomalyType.WrongPart);
            if (hasGtWrong) summary.GtWrongPartImages++;
            if (hasGtWrong == hasPredWrong) summary.WrongPartCorrectImages++;
            if (hasGtWrong && hasPredWrong) summary.WrongPartDetectedImages++;

            bool hasGtDefect = expAnomalies.Contains(AnomalyType.Defect);
            bool hasPredDefect = result.AnomalyTypes.Contains(AnomalyType.Defect);
            if (hasGtDefect) summary.GtDefectImages++;
            if (hasGtDefect == hasPredDefect) summary.DefectCorrectImages++;
            if (hasGtDefect && hasPredDefect) summary.DefectDetectedImages++;

            var row = new ImageEvaluationRow
            {
                FileName = fileName,
                FilePath = imgPath,
                Result = result,
                GtClassCounts = gtCounts,
                IsTotalCountExact = exactTotal,
                ExpectedStatus = expStatus,
                ExpectedReasons = expReasons,
                HasGtWrongPart = hasGtWrong,
                HasPredWrongPart = hasPredWrong,
                HasGtDefect = hasGtDefect,
                HasPredDefect = hasPredDefect,
                FalsePositives = imgFp,
                FalseNegatives = imgFn
            };
            summary.ImageRows.Add(row);

            if (row.IsJudgmentCorrect)
            {
                summary.CorrectJudgmentImages++;
            }
            else
            {
                summary.MisjudgedCases.Add(new MisjudgedCase
                {
                    FileName = fileName,
                    FilePath = imgPath,
                    Category = expStatus == InspectionStatus.NG ? "漏判" : "誤判",
                    Expected = $"{expStatus}",
                    Actual = $"{result.Status}",
                    Reason = imgErrorDetails.Count > 0 ? string.Join("、", imgErrorDetails) : "偵測類別/數量與標準標註不同"
                });
            }
        }

        summary.MeanInferenceMs = imageCount > 0 ? totalInferMs / imageCount : 0;

        // Compute per-class metrics + AP@50 + AP@50-95
        double sumAp50 = 0, sumAp5095 = 0;
        int validClasses = 0;
        int sumTp = 0, sumFp = 0, sumFn = 0;

        for (int c = 0; c < classNames.Count; c++)
        {
            string cn = classNames[c];
            int gtTotal = totalGtByClass.GetValueOrDefault(c, 0);
            int tp = opTp.GetValueOrDefault(c, 0);
            int fp = opFp.GetValueOrDefault(c, 0);
            int fn = opFn.GetValueOrDefault(c, 0);
            sumTp += tp; sumFp += fp; sumFn += fn;

            double p = tp + fp > 0 ? (double)tp / (tp + fp) : 0;
            double r = tp + fn > 0 ? (double)tp / (tp + fn) : 0;
            double f1 = p + r > 0 ? 2 * p * r / (p + r) : 0;

            double ap50 = ComputeAp(apPredsByClass[c], gtByImgAndClass, c, gtTotal, 0.50);
            double ap5095 = CocoIouThresholds
                .Average(t => ComputeAp(apPredsByClass[c], gtByImgAndClass, c, gtTotal, t));

            if (gtTotal > 0)
            {
                sumAp50 += ap50;
                sumAp5095 += ap5095;
                validClasses++;
            }

            var cm = new ClassEvaluationMetrics
            {
                ClassId = c,
                ClassName = cn,
                GroundTruthCount = gtTotal,
                PredictedCount = opPredCount.GetValueOrDefault(c, 0),
                TruePositives = tp,
                FalsePositives = fp,
                FalseNegatives = fn,
                Precision = p,
                Recall = r,
                F1Score = f1,
                Ap50 = ap50,
                Ap50To95 = ap5095,
                ExactCountImages = opExactCountImg.GetValueOrDefault(c, 0),
                TotalImages = imageCount
            };
            summary.ClassMetrics.Add(cm);

            var rule = recipe.ClassRules.FirstOrDefault(r0 =>
                r0.ClassName.Equals(cn, StringComparison.OrdinalIgnoreCase));
            if (rule?.IsDefectClass == true || cn.Contains("NG", StringComparison.OrdinalIgnoreCase))
            {
                summary.DefectMetrics = cm;
            }
        }

        summary.Precision = sumTp + sumFp > 0 ? (double)sumTp / (sumTp + sumFp) : 0;
        summary.Recall = sumTp + sumFn > 0 ? (double)sumTp / (sumTp + sumFn) : 0;
        summary.F1Score = summary.Precision + summary.Recall > 0
            ? 2 * summary.Precision * summary.Recall / (summary.Precision + summary.Recall)
            : 0;
        summary.Map50 = validClasses > 0 ? sumAp50 / validClasses : 0;
        summary.Map50To95 = validClasses > 0 ? sumAp5095 / validClasses : 0;

        var cmRowList = new List<int[]>();
        for (int r = 0; r < cmSize; r++)
        {
            var rowArr = new int[cmSize];
            for (int c2 = 0; c2 < cmSize; c2++)
                rowArr[c2] = cmCells[r, c2];
            cmRowList.Add(rowArr);
        }
        summary.ConfusionMatrix = new ConfusionMatrixData
        {
            Labels = classNames.ToList(),
            BackgroundLabel = "背景/未檢出",
            Cells = cmRowList
        };

        return summary;
    }

    private static List<DetectionBox> ApplyThresholdAndNms(
        List<DetectionBox> rawCandidates,
        double confidenceThreshold,
        double iouThreshold,
        bool classAgnosticNms)
    {
        var filtered = rawCandidates.Where(b => b.Confidence >= confidenceThreshold).ToList();
        var kept = YoloOnnxDetector.ApplyNms(filtered, iouThreshold, classAgnosticNms);
        for (int i = 0; i < kept.Count; i++)
            kept[i].Index = i + 1;
        return kept;
    }

    private static double ComputeAp(
        List<(int ImgIdx, float Conf, DetectionBox Box)> preds,
        Dictionary<(int ImgIdx, int ClassId), List<GroundTruthBox>> gtMap,
        int classId,
        int totalGt,
        double iouThreshold)
    {
        if (totalGt == 0 || preds.Count == 0) return 0;

        var sorted = preds.OrderByDescending(x => x.Conf).ToList();
        var matched = new Dictionary<int, bool[]>();

        var tp = new double[sorted.Count];
        var fp = new double[sorted.Count];

        for (int i = 0; i < sorted.Count; i++)
        {
            var (imgIdx, _, box) = sorted[i];
            if (!gtMap.TryGetValue((imgIdx, classId), out var gts) || gts.Count == 0)
            {
                fp[i] = 1;
                continue;
            }

            if (!matched.TryGetValue(imgIdx, out var used))
            {
                used = new bool[gts.Count];
                matched[imgIdx] = used;
            }

            double bestIou = 0;
            int bestJ = -1;
            for (int j = 0; j < gts.Count; j++)
            {
                if (used[j]) continue;
                double iou = YoloOnnxDetector.ComputeIoU(
                    box.X1, box.Y1, box.X2, box.Y2,
                    gts[j].X1, gts[j].Y1, gts[j].X2, gts[j].Y2);
                if (iou > bestIou)
                {
                    bestIou = iou;
                    bestJ = j;
                }
            }

            if (bestIou >= iouThreshold && bestJ >= 0)
            {
                used[bestJ] = true;
                tp[i] = 1;
            }
            else
            {
                fp[i] = 1;
            }
        }

        // Cumulative precision/recall
        var recalls = new double[sorted.Count + 2];
        var precisions = new double[sorted.Count + 2];
        double cumTp = 0, cumFp = 0;

        recalls[0] = 0;
        precisions[0] = 1;
        for (int i = 0; i < sorted.Count; i++)
        {
            cumTp += tp[i];
            cumFp += fp[i];
            recalls[i + 1] = cumTp / totalGt;
            precisions[i + 1] = cumTp / (cumTp + cumFp);
        }
        recalls[^1] = 1;
        precisions[^1] = 0;

        // Precision envelope
        for (int i = precisions.Length - 2; i >= 0; i--)
        {
            if (precisions[i] < precisions[i + 1])
                precisions[i] = precisions[i + 1];
        }

        // 101-point COCO interpolation
        double ap = 0;
        for (int k = 0; k <= 100; k++)
        {
            double r = k / 100.0;
            double maxP = 0;
            for (int i = 0; i < recalls.Length; i++)
            {
                if (recalls[i] >= r && precisions[i] > maxP)
                    maxP = precisions[i];
            }
            ap += maxP;
        }
        return ap / 101.0;
    }

    public static List<GroundTruthBox> LoadYoloLabels(
        string labelPath,
        int imgWidth,
        int imgHeight,
        IReadOnlyList<string> classNames)
    {
        var list = new List<GroundTruthBox>();
        foreach (var rawLine in File.ReadLines(labelPath))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrEmpty(line)) continue;
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5) continue;

            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int clsId))
                continue;
            if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double cx) ||
                !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double cy) ||
                !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double bw) ||
                !double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double bh))
                continue;

            double absCx = cx * imgWidth;
            double absCy = cy * imgHeight;
            double absW = bw * imgWidth;
            double absH = bh * imgHeight;

            string clsName = clsId >= 0 && clsId < classNames.Count
                ? classNames[clsId]
                : $"Class_{clsId}";

            list.Add(new GroundTruthBox
            {
                ClassId = clsId,
                ClassName = clsName,
                X1 = Math.Clamp(absCx - absW / 2.0, 0, imgWidth),
                Y1 = Math.Clamp(absCy - absH / 2.0, 0, imgHeight),
                X2 = Math.Clamp(absCx + absW / 2.0, 0, imgWidth),
                Y2 = Math.Clamp(absCy + absH / 2.0, 0, imgHeight)
            });
        }
        return list;
    }
}
