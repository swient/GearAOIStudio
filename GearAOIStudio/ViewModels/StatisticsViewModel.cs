using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GearAOIStudio.Models;
using Microsoft.Win32;

namespace GearAOIStudio.ViewModels;

public sealed class AnomalySummaryRow
{
    public string AnomalyName { get; set; } = string.Empty;
    public int Count { get; set; }
    public double RatioOfNg { get; set; }
    public string Description { get; set; } = string.Empty;
}

public partial class StatisticsViewModel : ObservableObject
{
    private readonly MainViewModel _main;

    public ObservableCollection<ChartDataPoint> AnomalyChartItems { get; } = [];
    public ObservableCollection<ChartDataPoint> ClassChartItems { get; } = [];
    public ObservableCollection<AnomalySummaryRow> AnomalyTable { get; } = [];

    [ObservableProperty] private int _totalInspected;
    [ObservableProperty] private int _okCount;
    [ObservableProperty] private int _ngCount;
    [ObservableProperty] private double _passRate;
    [ObservableProperty] private double _avgInferenceMs;
    [ObservableProperty] private int _totalPartsDetected;
    [ObservableProperty] private int _totalDefectCount;
    [ObservableProperty] private int _totalWrongPartCount;
    [ObservableProperty] private bool _hasStatistics;

    public StatisticsViewModel(MainViewModel main)
    {
        _main = main;
        Refresh();
    }

    public void Refresh()
    {
        var list = _main.SessionResults.ToList();
        TotalInspected = list.Count;
        HasStatistics = list.Count > 0;
        OkCount = list.Count(r => r.Status == InspectionStatus.OK);
        NgCount = list.Count(r => r.Status == InspectionStatus.NG);
        PassRate = TotalInspected > 0 ? (double)OkCount / TotalInspected : 0;
        AvgInferenceMs = TotalInspected > 0 ? list.Average(r => r.InferenceMs) : 0;
        TotalPartsDetected = list.Sum(r => r.TotalCount);
        TotalDefectCount = list.Count(r => r.AnomalyTypes.Contains(AnomalyType.Defect));
        TotalWrongPartCount = list.Count(r => r.AnomalyTypes.Contains(AnomalyType.WrongPart));

        var anomalyDefs = new (AnomalyType Type, string Color, string Desc)[]
        {
            (AnomalyType.Defect, "#C42B1C", "檢出缺齒、破損或變形瑕疵類別 (NGGear)"),
            (AnomalyType.WrongPart, "#D83B01", "出現配方禁止或不應存在的齒輪類別"),
            (AnomalyType.CountShortage, "#CA5010", "零件總數或特定類別數量低於標準"),
            (AnomalyType.CountExcess, "#8764B8", "零件總數或特定類別數量超過標準"),
            (AnomalyType.NoPart, "#5C5C5C", "影像中未偵測到任何齒輪零件")
        };

        AnomalyChartItems.Clear();
        AnomalyTable.Clear();
        foreach (var (t, color, desc) in anomalyDefs)
        {
            int cnt = list.Count(r => r.AnomalyTypes.Contains(t));
            string name = InspectionResult.FormatAnomaly(t);
            AnomalyChartItems.Add(new ChartDataPoint
            {
                Label = name,
                Value = cnt,
                DisplayValue = $"{cnt} 件",
                ColorHex = color
            });
            AnomalyTable.Add(new AnomalySummaryRow
            {
                AnomalyName = name,
                Count = cnt,
                RatioOfNg = NgCount > 0 ? (double)cnt / NgCount : 0,
                Description = desc
            });
        }

        int g13 = list.Sum(r => r.Gear13Count);
        int g14 = list.Sum(r => r.Gear14Count);
        int ngGear = list.Sum(r => r.NGGearCount);

        ClassChartItems.Clear();
        ClassChartItems.Add(new ChartDataPoint { Label = "Gear13", Value = g13, DisplayValue = $"{g13}", ColorHex = "#0F6CBD" });
        ClassChartItems.Add(new ChartDataPoint { Label = "Gear14", Value = g14, DisplayValue = $"{g14}", ColorHex = "#038387" });
        ClassChartItems.Add(new ChartDataPoint { Label = "NGGear", Value = ngGear, DisplayValue = $"{ngGear}", ColorHex = "#C42B1C" });
    }

    [RelayCommand]
    private void ExportStatisticsExcel()
    {
        if (_main.SessionResults.Count == 0) return;
        var dlg = new SaveFileDialog
        {
            Title = "匯出檢測統計報表 Excel",
            FileName = $"AOI_Statistics_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx",
            Filter = "Excel 活頁簿|*.xlsx"
        };
        if (dlg.ShowDialog() == true)
        {
            _main.ExportService.ExportResultsToExcel(_main.SessionResults, dlg.FileName);
            _main.StatusBarMessage = $"已匯出結果統計 Excel：{dlg.FileName}";
        }
    }
}
