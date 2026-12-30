using System.Collections.ObjectModel;
using System.Diagnostics;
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

public partial class LiveCameraViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private CancellationTokenSource? _cts;
    private Task? _captureTask;
    private InspectionResult? _lastResult;
    private static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".webp"];

    public ObservableCollection<int> CameraIndices { get; } = [0, 1, 2, 3];
    public ObservableCollection<DetectionBox> LiveDetections { get; } = [];

    [ObservableProperty] private int _selectedCameraIndex = 0;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isSimulating;
    [ObservableProperty] private string _modeStatusText = "尚未啟動即時檢測";
    [ObservableProperty] private BitmapSource? _liveFrame;
    [ObservableProperty] private double _currentFps;
    [ObservableProperty] private double _currentInferenceMs;
    [ObservableProperty] private string _resolutionText = "--";
    [ObservableProperty] private InspectionStatus _liveStatus = InspectionStatus.Pending;
    [ObservableProperty] private bool _isAlertBorderVisible;
    [ObservableProperty] private int _liveTotalCount;
    [ObservableProperty] private int _liveGear13Count;
    [ObservableProperty] private int _liveGear14Count;
    [ObservableProperty] private int _liveNgGearCount;
    [ObservableProperty] private string _liveReasonsText = "等待畫面輸入...";
    [ObservableProperty] private int _framesProcessed;
    [ObservableProperty] private DetectionBox? _selectedBox;

    public bool HasLiveFrame => LiveFrame != null;
    partial void OnLiveFrameChanged(BitmapSource? value) => OnPropertyChanged(nameof(HasLiveFrame));

    public LiveCameraViewModel(MainViewModel main)
    {
        _main = main;
    }

    [RelayCommand]
    private void StartCamera()
    {
        if (IsRunning || !_main.IsModelLoaded) return;
        IsSimulating = false;
        FramesProcessed = 0;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        int camIndex = SelectedCameraIndex;

        IsRunning = true;
        ModeStatusText = $"正在開啟攝影機 #{camIndex}...";

        _captureTask = Task.Run(() => RunCameraLoop(camIndex, token), token);
    }

    [RelayCommand]
    private void StartSimulatedStream()
    {
        if (IsRunning || !_main.IsModelLoaded) return;
        var dir = AppPaths.DefaultDatasetImagesPath;
        if (!Directory.Exists(dir))
        {
            ModeStatusText = "找不到模擬資料夾 dataset/images";
            return;
        }
        var files = Directory.GetFiles(dir)
            .Where(f => ImageExtensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (files.Count == 0)
        {
            ModeStatusText = "模擬資料夾內無影像";
            return;
        }

        IsSimulating = true;
        FramesProcessed = 0;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        IsRunning = true;
        ModeStatusText = $"模擬串流執行中（循環播放 {files.Count} 張齒輪影像）";

        _captureTask = Task.Run(() => RunSimulatedLoop(files, token), token);
    }

    [RelayCommand]
    public void StopCapture()
    {
        _cts?.Cancel();
        _cts = null;
        IsRunning = false;
        IsSimulating = false;
        IsAlertBorderVisible = false;
        ModeStatusText = "已停止即時檢測";
    }

    private void RunCameraLoop(int camIndex, CancellationToken token)
    {
        VideoCapture? cap = null;
        try
        {
            cap = new VideoCapture(camIndex, VideoCaptureAPIs.DSHOW);
            if (!cap.IsOpened())
            {
                cap.Dispose();
                cap = new VideoCapture(camIndex);
            }

            if (!cap.IsOpened())
            {
                Application.Current?.Dispatcher.Invoke(() =>
                {
                    ModeStatusText = $"無法開啟攝影機 #{camIndex}。請確認裝置連接，或改用「模擬資料夾串流」測試 FPS 與警示。";
                    IsRunning = false;
                });
                return;
            }

            cap.Set(VideoCaptureProperties.FrameWidth, 1280);
            cap.Set(VideoCaptureProperties.FrameHeight, 720);

            Application.Current?.Dispatcher.Invoke(() =>
                ModeStatusText = $"攝影機 #{camIndex} 即時檢測中");

            var fpsWatch = Stopwatch.StartNew();
            int fpsFrames = 0;
            using var frame = new Mat();

            while (!token.IsCancellationRequested)
            {
                if (!cap.Read(frame) || frame.Empty())
                {
                    Thread.Sleep(15);
                    continue;
                }

                ProcessFrame(frame, $"Camera_{camIndex}_{DateTime.Now:HHmmss_fff}", fpsWatch, ref fpsFrames, token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Application.Current?.Dispatcher.Invoke(() =>
            {
                ModeStatusText = $"攝影機錯誤：{ex.Message}";
                IsRunning = false;
            });
        }
        finally
        {
            cap?.Release();
            cap?.Dispose();
        }
    }

    private void RunSimulatedLoop(List<string> files, CancellationToken token)
    {
        var fpsWatch = Stopwatch.StartNew();
        int fpsFrames = 0;
        int idx = 0;

        try
        {
            while (!token.IsCancellationRequested)
            {
                var path = files[idx % files.Count];
                idx++;

                using var mat = Cv2.ImRead(path, ImreadModes.Color);
                if (!mat.Empty())
                {
                    // Downscale 4K sample to 1280x720 for realistic live camera streaming speed
                    using var displayMat = new Mat();
                    if (mat.Cols > 1280)
                    {
                        double ratio = 1280.0 / mat.Cols;
                        Cv2.Resize(mat, displayMat, new OpenCvSharp.Size(1280, (int)Math.Round(mat.Rows * ratio)));
                    }
                    else
                    {
                        mat.CopyTo(displayMat);
                    }

                    ProcessFrame(displayMat, Path.GetFileName(path), fpsWatch, ref fpsFrames, token);
                }

                // Slight pacing so operator can clearly observe each simulated frame & alert
                token.WaitHandle.WaitOne(180);
            }
        }
        catch (OperationCanceledException) { }
    }

    private void ProcessFrame(Mat frame, string frameName, Stopwatch fpsWatch, ref int fpsFrames, CancellationToken token)
    {
        var conf = _main.Settings.ConfidenceThreshold;
        var iou = _main.Settings.IouThreshold;
        var agnostic = _main.Settings.ClassAgnosticNms;
        var recipe = _main.ActiveRecipe;

        var (boxes, ms) = _main.Detector.Detect(frame, conf, iou, agnostic);
        var result = _main.RuleEngine.Evaluate(
            frameName, frame.Cols, frame.Rows, boxes, recipe,
            _main.Detector.ModelName, conf, iou, ms);
        result.FileName = frameName;

        var bmp = ImageAnnotationService.MatToBitmapSource(frame);
        fpsFrames++;
        double elapsedSec = fpsWatch.Elapsed.TotalSeconds;
        double fps = elapsedSec >= 0.5 ? fpsFrames / elapsedSec : CurrentFps;
        if (elapsedSec >= 1.0)
        {
            fpsFrames = 0;
            fpsWatch.Restart();
        }

        if (token.IsCancellationRequested) return;

        Application.Current?.Dispatcher.Invoke(() =>
        {
            _lastResult = result;
            LiveFrame = bmp;
            SelectedBox = null;
            LiveDetections.Clear();
            foreach (var d in result.Detections) LiveDetections.Add(d);

            ResolutionText = $"{frame.Cols} × {frame.Rows}";
            CurrentInferenceMs = ms;
            if (fps > 0) CurrentFps = fps;
            LiveStatus = result.Status;
            IsAlertBorderVisible = result.Status == InspectionStatus.NG && _main.Settings.EnableVisualAlert;
            LiveTotalCount = result.TotalCount;
            LiveGear13Count = result.Gear13Count;
            LiveGear14Count = result.Gear14Count;
            LiveNgGearCount = result.NGGearCount;
            LiveReasonsText = result.ReasonsSummary;
            FramesProcessed++;
        });

        if (result.Status == InspectionStatus.NG)
        {
            _main.AlertService.TriggerNgAlert(IsSimulating ? "模擬串流" : "即時攝影機",
                result, _main.Settings.EnableSoundAlert);
        }
    }

    /// <summary>更換模型時停止即時檢測並清除畫面、偵測框與統計數值。</summary>
    public void ClearInspection()
    {
        var cts = _cts;
        StopCapture();
        cts?.Dispose();
        _lastResult = null;
        _captureTask = null;

        LiveDetections.Clear();
        SelectedBox = null;
        LiveFrame = null;
        CurrentFps = 0;
        CurrentInferenceMs = 0;
        ResolutionText = "--";
        LiveStatus = InspectionStatus.Pending;
        IsAlertBorderVisible = false;
        LiveTotalCount = 0;
        LiveGear13Count = 0;
        LiveGear14Count = 0;
        LiveNgGearCount = 0;
        LiveReasonsText = "模型已更換，請重新啟動即時檢測";
        FramesProcessed = 0;
        ModeStatusText = "模型已更換，即時檢測已停止，請重新啟動";
    }

    [RelayCommand]
    private void SaveSnapshot()
    {
        if (LiveFrame == null || _lastResult == null) return;
        var dlg = new SaveFileDialog
        {
            Title = "儲存即時快照與標示結果",
            FileName = $"Live_{_lastResult.Status}_{DateTime.Now:yyyyMMdd_HHmmss}.png",
            Filter = "PNG 影像|*.png|JPEG 影像|*.jpg"
        };
        if (dlg.ShowDialog() == true)
        {
            var rendered = ImageAnnotationService.RenderAnnotatedBitmap(LiveFrame, _lastResult, true, true, true);
            ImageAnnotationService.SaveBitmapSource(rendered, dlg.FileName);
            _main.StatusBarMessage = $"已儲存即時快照：{dlg.FileName}";
        }
    }
}
