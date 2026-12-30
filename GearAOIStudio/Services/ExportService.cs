using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;
using GearAOIStudio.Models;

namespace GearAOIStudio.Services;

public sealed class ExportService
{
    public void ExportResultsToCsv(IEnumerable<InspectionResult> results, string filePath)
    {
        var list = results.ToList();
        var sb = new StringBuilder();
        sb.AppendLine("檢測時間,檔名,影像寬度,影像高度,總數量,Gear13數量,Gear14數量,NGGear數量,判定結果,異常類型,異常原因,推論耗時(ms),信心門檻,IoU門檻,配方名稱,模型名稱,偵測框座標(左上->右下)");

        foreach (var r in list)
        {
            var coords = string.Join(" | ", r.Detections.Select(d =>
                $"#{d.Index} {d.ClassName}({d.Confidence:F2}) {d.CoordinatesText}"));

            sb.AppendLine(string.Join(",",
                CsvEscape(r.Timestamp.ToString("yyyy-MM-dd HH:mm:ss")),
                CsvEscape(r.FileName),
                r.ImageWidth,
                r.ImageHeight,
                r.TotalCount,
                r.Gear13Count,
                r.Gear14Count,
                r.NGGearCount,
                CsvEscape(r.Status.ToString()),
                CsvEscape(r.AnomalySummary),
                CsvEscape(r.ReasonsSummary),
                r.InferenceMs.ToString("F2"),
                r.ConfidenceThreshold.ToString("F2"),
                r.IouThreshold.ToString("F2"),
                CsvEscape(r.RecipeName),
                CsvEscape(r.ModelName),
                CsvEscape(coords)));
        }

        EnsureParentDir(filePath);
        File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    public void ExportResultsToExcel(IEnumerable<InspectionResult> results, string filePath)
    {
        var list = results.ToList();
        WriteWorkbook(filePath,
        [
            ("結果統計摘要", BuildSummaryRows(list), [30, 22, 20, 30]),
            ("檢測結果明細", BuildDetailRows(list), [20, 28, 10, 10, 10, 10, 10, 28, 12, 22, 42, 12, 12, 24]),
            ("偵測框座標明細", BuildBoxRows(list), [26, 8, 12, 12, 10, 10, 10, 10, 12, 12, 10])
        ]);
    }

    public void ExportEvaluationToExcel(EvaluationSummary eval, string filePath)
    {
        WriteWorkbook(filePath,
        [
            ("模型評估摘要", BuildEvaluationRows(eval), [24, 20, 16, 16, 16, 16, 16, 16, 16, 18]),
            ("瑕疵漏檢案例", BuildCaseRows(eval.DefectMissedCases), [28, 16, 24, 40]),
            ("判錯影像", BuildCaseRows(eval.MisjudgedCases), [28, 16, 16, 16]),
            ("偵測誤差", BuildCaseRows(eval.DetectionErrors), [28, 16, 24, 40])
        ]);
    }

    private static void WriteWorkbook(
        string filePath,
        IReadOnlyList<(string Name, List<List<XCell>> Rows, double[] Widths)> sheets)
    {
        EnsureParentDir(filePath);
        if (File.Exists(filePath))
            File.Delete(filePath);

        using var zip = ZipFile.Open(filePath, ZipArchiveMode.Create);
        WriteZipEntry(zip, "[Content_Types].xml", BuildContentTypesXml(sheets.Count));
        WriteZipEntry(zip, "_rels/.rels", BuildRootRelsXml());
        WriteZipEntry(zip, "xl/workbook.xml", BuildWorkbookXml(sheets.Select(s => s.Name).ToList()));
        WriteZipEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml(sheets.Count));
        WriteZipEntry(zip, "xl/styles.xml", BuildStylesXml());

        for (int i = 0; i < sheets.Count; i++)
            WriteZipEntry(zip, $"xl/worksheets/sheet{i + 1}.xml",
                BuildWorksheetXml(sheets[i].Rows, sheets[i].Widths));
    }

    public int ExportAnnotatedBatch(
        IEnumerable<InspectionResult> results,
        string outputFolder,
        bool showConfidence = true,
        bool showCoordinates = true,
        IProgress<(int Current, int Total, string FileName)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outputFolder);
        var list = results.Where(r => !string.IsNullOrEmpty(r.FilePath) && File.Exists(r.FilePath)).ToList();
        int exported = 0;

        for (int i = 0; i < list.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var r = list[i];
            progress?.Report((i + 1, list.Count, r.FileName));

            string prefix = r.Status == InspectionStatus.NG ? "NG_" : "OK_";
            string outName = $"{prefix}{Path.GetFileNameWithoutExtension(r.FileName)}.png";
            string outPath = Path.Combine(outputFolder, outName);
            ImageAnnotationService.SaveAnnotatedImage(r.FilePath, outPath, r, showConfidence, showCoordinates);
            exported++;
        }

        return exported;
    }

    private static List<List<XCell>> BuildSummaryRows(List<InspectionResult> list)
    {
        int total = list.Count;
        int ok = list.Count(r => r.Status == InspectionStatus.OK);
        int ng = list.Count(r => r.Status == InspectionStatus.NG);
        double passRate = total > 0 ? (double)ok / total : 0;
        double avgMs = total > 0 ? list.Average(r => r.InferenceMs) : 0;
        int totalParts = list.Sum(r => r.TotalCount);
        double avgParts = total > 0 ? (double)totalParts / total : 0;

        var rows = new List<List<XCell>>
        {
            new() { Header("Gear AOI Studio 檢測統計報告"), Header("數值"), Header("說明"), Header("備註") },
            new() { Text("報告產生時間"), Text(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")), Text("自動匯出"), Text("") },
            new() { Text("檢測總張數"), Num(total), Text("總影像數量"), Text("") },
            new() { Text("合格張數 (OK)"), Num(ok), Text("完全符合檢測規則"), Text("") },
            new() { Text("不合格張數 (NG)"), Num(ng), Text("違反任一檢測規則"), Text("") },
            new() { Text("合格率 (%)"), Text($"{passRate * 100:F2}%"), Text("OK 張數 ÷ 總張數"), Text("") },
            new() { Text("累積偵測零件總數"), Num(totalParts), Text("所有影像偵測到的零件總數"), Text($"平均每張 {avgParts:F2} 個") },
            new() { Text("平均推論耗時 (ms)"), Num(Math.Round(avgMs, 2)), Text("單張平均推論速度"), Text("") },
            new() { Text(""), Text(""), Text(""), Text("") },
            new() { Header("各類別偵測零件總數"), Header("偵測數量"), Header("佔零件總數比例"), Header("說明") }
        };

        foreach (var (className, desc) in ResolveClassTotals(list))
        {
            int cnt = list.Sum(r => r.ClassCounts.GetValueOrDefault(className, 0));
            double ratio = totalParts > 0 ? (double)cnt / totalParts : 0;
            rows.Add([Text(className), Num(cnt), Text($"{ratio * 100:F1}%"), Text(desc)]);
        }

        rows.Add([Text(""), Text(""), Text(""), Text("")]);
        rows.Add([Header("異常類型統計"), Header("出現次數"), Header("佔NG比例"), Header("說明")]);

        foreach (var anomaly in new[] { AnomalyType.Defect, AnomalyType.WrongPart, AnomalyType.CountShortage, AnomalyType.CountExcess, AnomalyType.NoPart })
        {
            int cnt = list.Count(r => r.AnomalyTypes.Contains(anomaly));
            double ratio = ng > 0 ? (double)cnt / ng : 0;
            rows.Add([Text(InspectionResult.FormatAnomaly(anomaly)), Num(cnt), Text($"{ratio * 100:F1}%"), Text("同一影像可同時含多種異常")]);
        }

        return rows;
    }

    /// <summary>
    /// 依「標準類別優先、其餘依名稱排序」回傳要統計的類別清單與說明文字。
    /// 標準類別即使偵測數量為 0 也會列出，方便比對配方。
    /// </summary>
    private static List<(string ClassName, string Description)> ResolveClassTotals(List<InspectionResult> list)
    {
        var result = new List<(string, string)>
        {
            ("Gear13", "合格類別 Gear13 偵測框總數"),
            ("Gear14", "合格類別 Gear14 偵測框總數"),
            ("NGGear", "瑕疵類別 NGGear 偵測框總數")
        };

        var known = result.Select(x => x.Item1).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var others = list
            .SelectMany(r => r.ClassCounts.Keys)
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(k => !known.Contains(k))
            .OrderBy(k => k, StringComparer.OrdinalIgnoreCase);

        foreach (var name in others)
            result.Add((name, $"{name} 類別偵測框總數"));

        return result;
    }

    private static List<List<XCell>> BuildEvaluationRows(EvaluationSummary eval)
    {
        var rows = new List<List<XCell>>
        {
            new() { Header("Gear AOI Studio 模型評估報告"), Header("指標數值"), Header("驗證條件") },
            new() { Text("報告產生時間"), Text(eval.EvaluatedAt.ToString("yyyy-MM-dd HH:mm:ss")), Text("自動匯出") },
            new() { Text("模型檔案"), Text(eval.ModelName), Text($"Conf={eval.ConfidenceThreshold:F2}, IoU={eval.IouThreshold:F2}") },
            new() { Text("評估張數"), Num(eval.TotalImages), Text($"有效標註 {eval.EvaluatedLabels} 張") },
            new() { Text("Precision"), Text($"{eval.Precision * 100:F2}%"), Text("IoU ≥ 0.50") },
            new() { Text("Recall"), Text($"{eval.Recall * 100:F2}%"), Text("IoU ≥ 0.50") },
            new() { Text("mAP@50"), Text($"{eval.Map50 * 100:F2}%"), Text("COCO 101-point") },
            new() { Text("mAP@50-95"), Text($"{eval.Map50To95 * 100:F2}%"), Text("IoU 0.50:0.05:0.95") },
            new() { Text("總計數正確率"), Text($"{eval.TotalCountAccuracy * 100:F2}%"), Text($"{eval.ExactTotalCountImages}/{eval.TotalImages}") },
            new() { Text("合格判定正確率"), Text($"{eval.JudgmentAccuracy * 100:F2}%"), Text($"{eval.CorrectJudgmentImages}/{eval.TotalImages}") },
            new()
            {
                Text("錯件判定正確率"), Text($"{eval.WrongPartAccuracy * 100:F2}%"),
                Text($"{eval.WrongPartCorrectImages}/{eval.TotalImages}（GT 含錯件 {eval.GtWrongPartImages} 張，命中率 {eval.WrongPartHitRate * 100:F1}%）")
            },
            new()
            {
                Text("瑕疵判定正確率"), Text($"{eval.DefectAccuracy * 100:F2}%"),
                Text($"{eval.DefectCorrectImages}/{eval.TotalImages}（GT 含瑕疵 {eval.GtDefectImages} 張，命中率 {eval.DefectHitRate * 100:F1}%）")
            },
            new() { Text(""), Text(""), Text("") },
            new()
            {
                Header("各類別指標"), Header("GT 數"), Header("TP"), Header("FP"), Header("FN"),
                Header("Precision"), Header("Recall"), Header("AP@50"), Header("AP@50-95"), Header("計數正確率")
            }
        };

        foreach (var cm in eval.ClassMetrics)
        {
            rows.Add([
                Text(cm.ClassName),
                Num(cm.GroundTruthCount),
                Num(cm.TruePositives),
                Num(cm.FalsePositives),
                Num(cm.FalseNegatives),
                Text($"{cm.Precision * 100:F2}%"),
                Text($"{cm.Recall * 100:F2}%"),
                Text($"{cm.Ap50 * 100:F2}%"),
                Text($"{cm.Ap50To95 * 100:F2}%"),
                Text($"{cm.ClassCountAccuracy * 100:F2}%")
            ]);
        }

        if (eval.ConfusionMatrix is { Cells.Count: > 0 } matrix)
        {
            var colLabels = matrix.Labels.Concat([matrix.BackgroundLabel]).ToList();
            rows.Add([Text(""), Text(""), Text(""), Text("")]);
            rows.Add([Header("混淆矩陣（實際＼預測，列百分比）"), Header(""), Header(""), Header("驗證條件：IoU ≥ 0.50")]);
            var headerRow = new List<XCell> { Header("實際＼預測") };
            headerRow.AddRange(colLabels.Select(Header));
            rows.Add(headerRow);

            for (int r = 0; r < matrix.Cells.Count && r < colLabels.Count; r++)
            {
                var row = new List<XCell> { Text(colLabels[r]) };
                var cells = matrix.Cells[r];
                int rowSum = 0;
                for (int c = 0; c < colLabels.Count; c++)
                    rowSum += c < cells.Length ? cells[c] : 0;
                for (int c = 0; c < colLabels.Count; c++)
                {
                    int count = c < cells.Length ? cells[c] : 0;
                    double pct = rowSum > 0 ? (double)count / rowSum : 0;
                    row.Add(Text($"{pct * 100:F1}%"));
                }
                rows.Add(row);
            }
        }

        return rows;
    }

    private static List<List<XCell>> BuildCaseRows(IEnumerable<MisjudgedCase> cases)
    {
        var rows = new List<List<XCell>>
        {
            new() { Header("檔名"), Header("類型"), Header("預期"), Header("實際") }
        };
        foreach (var c in cases)
        {
            rows.Add([Text(c.FileName), Text(c.Category), Text(c.Expected), Text(c.Actual)]);
        }
        return rows;
    }

    private static List<List<XCell>> BuildDetailRows(List<InspectionResult> list)
    {
        var rows = new List<List<XCell>>
        {
            new()
            {
                Header("檢測時間"), Header("檔名"), Header("總數"),
                Header("Gear13"), Header("Gear14"), Header("NGGear"),
                Header("各類別數量"), Header("判定結果"), Header("信心門檻"), Header("異常類型"),
                Header("異常原因"), Header("推論(ms)"), Header("寬x高"), Header("配方名稱")
            }
        };

        foreach (var r in list)
        {
            int statusStyle = r.Status == InspectionStatus.OK ? 2 : r.Status == InspectionStatus.NG ? 3 : 0;
            rows.Add([
                Text(r.Timestamp.ToString("yyyy-MM-dd HH:mm:ss")),
                Text(r.FileName),
                Num(r.TotalCount),
                Num(r.Gear13Count),
                Num(r.Gear14Count),
                Num(r.NGGearCount),
                Text(r.ClassCountsSummary),
                new XCell(r.Status.ToString(), false, statusStyle),
                Num(Math.Round(r.ConfidenceThreshold, 2)),
                Text(r.AnomalySummary),
                Text(r.ReasonsSummary),
                Num(Math.Round(r.InferenceMs, 2)),
                Text($"{r.ImageWidth}x{r.ImageHeight}"),
                Text(r.RecipeName)
            ]);
        }
        return rows;
    }

    private static List<List<XCell>> BuildBoxRows(List<InspectionResult> list)
    {
        var rows = new List<List<XCell>>
        {
            new()
            {
                Header("檔名"), Header("編號"), Header("類別名稱"),
                Header("信心分數"), Header("X1(左上)"), Header("Y1(左上)"),
                Header("X2(右下)"), Header("Y2(右下)"), Header("寬度"),
                Header("高度"), Header("標記")
            }
        };

        foreach (var r in list)
        {
            foreach (var b in r.Detections)
            {
                rows.Add([
                    Text(r.FileName),
                    Num(b.Index),
                    Text(b.ClassName),
                    Num(Math.Round(b.Confidence, 4)),
                    Num(Math.Round(b.X1, 1)),
                    Num(Math.Round(b.Y1, 1)),
                    Num(Math.Round(b.X2, 1)),
                    Num(Math.Round(b.Y2, 1)),
                    Num(Math.Round(b.Width, 1)),
                    Num(Math.Round(b.Height, 1)),
                    new XCell(b.FlagText, false, b.IsDefect || b.IsWrongPart ? 3 : 0)
                ]);
            }
        }
        return rows;
    }

    private readonly record struct XCell(string Value, bool IsNumber, int StyleIndex);
    private static XCell Header(string v) => new(v, false, 1);
    private static XCell Text(string v) => new(v, false, 0);
    private static XCell Num(double v) => new(v.ToString(System.Globalization.CultureInfo.InvariantCulture), true, 0);

    private static string BuildWorksheetXml(List<List<XCell>> rows, double[] colWidths)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        sb.Append("<cols>");
        for (int i = 0; i < colWidths.Length; i++)
            sb.Append($"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{colWidths[i]}\" customWidth=\"1\"/>");
        sb.Append("</cols><sheetData>");

        for (int r = 0; r < rows.Count; r++)
        {
            int rowIdx = r + 1;
            sb.Append($"<row r=\"{rowIdx}\">");
            var row = rows[r];
            for (int c = 0; c < row.Count; c++)
            {
                string cellRef = $"{ColName(c)}{rowIdx}";
                var cell = row[c];
                string sAttr = cell.StyleIndex > 0 ? $" s=\"{cell.StyleIndex}\"" : string.Empty;
                if (cell.IsNumber)
                {
                    sb.Append($"<c r=\"{cellRef}\"{sAttr}><v>{cell.Value}</v></c>");
                }
                else
                {
                    string escaped = SecurityElement.Escape(cell.Value) ?? string.Empty;
                    sb.Append($"<c r=\"{cellRef}\" t=\"inlineStr\"{sAttr}><is><t>{escaped}</t></is></c>");
                }
            }
            sb.Append("</row>");
        }
        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    private static string ColName(int index)
    {
        string name = string.Empty;
        int n = index;
        while (n >= 0)
        {
            name = (char)('A' + (n % 26)) + name;
            n = (n / 26) - 1;
        }
        return name;
    }

    private static string BuildContentTypesXml(int sheetCount)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">""");
        sb.Append("""<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>""");
        sb.Append("""<Default Extension="xml" ContentType="application/xml"/>""");
        sb.Append("""<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>""");
        sb.Append("""<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>""");
        for (int i = 1; i <= sheetCount; i++)
            sb.Append($"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
        sb.Append("</Types>");
        return sb.ToString();
    }

    private static string BuildRootRelsXml() => """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
        </Relationships>
        """;

    private static string BuildWorkbookXml(IReadOnlyList<string> sheetNames)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");
        sb.Append("<sheets>");
        for (int i = 0; i < sheetNames.Count; i++)
        {
            string name = SecurityElement.Escape(sheetNames[i]) ?? $"Sheet{i + 1}";
            sb.Append($"<sheet name=\"{name}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
        }
        sb.Append("</sheets></workbook>");
        return sb.ToString();
    }

    private static string BuildWorkbookRelsXml(int sheetCount)
    {
        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");
        for (int i = 1; i <= sheetCount; i++)
            sb.Append($"<Relationship Id=\"rId{i}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i}.xml\"/>");
        sb.Append($"<Relationship Id=\"rId{sheetCount + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
        sb.Append("</Relationships>");
        return sb.ToString();
    }

    private static string BuildStylesXml() => """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <fonts count="4">
            <font><sz val="11"/><name val="Microsoft JhengHei UI"/></font>
            <font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Microsoft JhengHei UI"/></font>
            <font><b/><sz val="11"/><color rgb="FF0E700E"/><name val="Microsoft JhengHei UI"/></font>
            <font><b/><sz val="11"/><color rgb="FFC42B1C"/><name val="Microsoft JhengHei UI"/></font>
          </fonts>
          <fills count="5">
            <fill><patternFill patternType="none"/></fill>
            <fill><patternFill patternType="gray125"/></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FF0F6CBD"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFE6F4EA"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFFCE8E6"/></patternFill></fill>
          </fills>
          <borders count="2">
            <border><left/><right/><top/><bottom/><diagonal/></border>
            <border>
              <left style="thin"><color rgb="FFD9D9D9"/></left>
              <right style="thin"><color rgb="FFD9D9D9"/></right>
              <top style="thin"><color rgb="FFD9D9D9"/></top>
              <bottom style="thin"><color rgb="FFD9D9D9"/></bottom>
              <diagonal/>
            </border>
          </borders>
          <cellXfs count="4">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="1" applyBorder="1"/>
            <xf numFmtId="0" fontId="1" fillId="2" borderId="1" applyFont="1" applyFill="1" applyBorder="1"/>
            <xf numFmtId="0" fontId="2" fillId="3" borderId="1" applyFont="1" applyFill="1" applyBorder="1"/>
            <xf numFmtId="0" fontId="3" fillId="4" borderId="1" applyFont="1" applyFill="1" applyBorder="1"/>
          </cellXfs>
        </styleSheet>
        """;

    private static void WriteZipEntry(ZipArchive zip, string entryName, string content)
    {
        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content.Trim());
    }

    private static string CsvEscape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }

    private static void EnsureParentDir(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
    }
}
