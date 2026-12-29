using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using GearAOIStudio.Models;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

namespace GearAOIStudio.Services;

public sealed class YoloOnnxDetector : IDisposable
{
    private readonly object _lock = new();
    private InferenceSession? _session;
    private string _inputName = "images";
    private int _inputWidth = 640;
    private int _inputHeight = 640;
    private string[] _classNames = ["Gear13", "Gear14", "NGGear"];
    private string _modelPath = string.Empty;
    private float[] _inputBuffer = new float[1 * 3 * 640 * 640];

    public bool IsLoaded => _session != null;
    public string ModelPath => _modelPath;
    public string ModelName => string.IsNullOrEmpty(_modelPath) ? "未載入模型" : Path.GetFileName(_modelPath);
    public IReadOnlyList<string> ClassNames => _classNames;
    public int InputWidth => _inputWidth;
    public int InputHeight => _inputHeight;

    /// <summary>目前實際使用的推論裝置（CPU 或 GPU (DirectML)）。</summary>
    public string ExecutionProvider { get; private set; } = "CPU";

    /// <summary>此環境是否具備可用 GPU（DirectML，支援 NVIDIA / AMD / Intel）。</summary>
    public static bool IsGpuAvailable { get; } = QueryGpuAvailability();

    private static bool QueryGpuAvailability()
    {
        try
        {
            if (!OrtEnv.Instance().GetAvailableProviders()
                    .Any(p => p.Contains("DML", StringComparison.OrdinalIgnoreCase)))
                return false;

            // 檢查系統是否安裝了非基本顯示卡的實體 GPU 驅動
            using var classKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (classKey == null) return false;

            foreach (var subName in classKey.GetSubKeyNames())
            {
                if (!subName.All(char.IsDigit)) continue;
                using var devKey = classKey.OpenSubKey(subName);
                if (devKey?.GetValue("DriverDesc") is not string desc || string.IsNullOrWhiteSpace(desc))
                    continue;
                if (desc.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase))
                    continue;
                return true;
            }
        }
        catch
        {
            // 無法判定時視為不支援 GPU
        }
        return false;
    }

    public void LoadModel(string modelPath, bool useGpu = false)
    {
        if (!File.Exists(modelPath))
            throw new FileNotFoundException($"找不到 ONNX 模型檔案：{modelPath}", modelPath);

        lock (_lock)
        {
            _session?.Dispose();
            _session = null;

            string provider = "CPU";
            InferenceSession? session = null;

            if (useGpu && IsGpuAvailable)
            {
                try
                {
                    using var gpuOptions = new SessionOptions
                    {
                        GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                        ExecutionMode = ExecutionMode.ORT_SEQUENTIAL
                    };
                    gpuOptions.AppendExecutionProvider_DML(0);
                    session = new InferenceSession(modelPath, gpuOptions);
                    provider = "GPU (DirectML)";
                }
                catch
                {
                    session?.Dispose();
                    session = null;
                }
            }

            if (session == null)
            {
                using var cpuOptions = new SessionOptions
                {
                    GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL,
                    ExecutionMode = ExecutionMode.ORT_SEQUENTIAL
                };
                session = new InferenceSession(modelPath, cpuOptions);
            }

            _session = session;
            ExecutionProvider = provider;
            _modelPath = modelPath;

            var inputMeta = _session.InputMetadata.First();
            _inputName = inputMeta.Key;
            var dims = inputMeta.Value.Dimensions;
            if (dims.Length == 4)
            {
                _inputHeight = dims[2] > 0 ? dims[2] : 640;
                _inputWidth = dims[3] > 0 ? dims[3] : 640;
            }
            else
            {
                _inputWidth = 640;
                _inputHeight = 640;
            }

            _inputBuffer = new float[3 * _inputWidth * _inputHeight];
            ParseModelMetadata(_session);
        }
    }

    private void ParseModelMetadata(InferenceSession session)
    {
        try
        {
            var meta = session.ModelMetadata.CustomMetadataMap;
            if (meta != null && meta.TryGetValue("names", out var namesRaw) && !string.IsNullOrWhiteSpace(namesRaw))
            {
                // Format: {0: 'Gear13', 1: 'Gear14', 2: 'NGGear'}
                var matches = Regex.Matches(namesRaw, @"(\d+)\s*:\s*['""]([^'""]+)['""]");
                if (matches.Count > 0)
                {
                    var dict = new SortedDictionary<int, string>();
                    foreach (Match m in matches)
                    {
                        if (int.TryParse(m.Groups[1].Value, out var id))
                            dict[id] = m.Groups[2].Value;
                    }
                    if (dict.Count > 0)
                    {
                        _classNames = dict.Values.ToArray();
                        return;
                    }
                }
            }

            // Fallback from output tensor shape [1, 4+C, N]
            var outMeta = session.OutputMetadata.First().Value;
            if (outMeta.Dimensions.Length == 3 && outMeta.Dimensions[1] > 4 && outMeta.Dimensions[1] <= 100)
            {
                int count = outMeta.Dimensions[1] - 4;
                if (count == 3)
                {
                    _classNames = ["Gear13", "Gear14", "NGGear"];
                }
                else
                {
                    _classNames = Enumerable.Range(0, count).Select(i => $"Class_{i}").ToArray();
                }
            }
        }
        catch
        {
            _classNames = ["Gear13", "Gear14", "NGGear"];
        }
    }

    public (List<DetectionBox> Boxes, double InferenceMs) Detect(
        Mat bgrImage,
        double confidenceThreshold = 0.25,
        double iouThreshold = 0.45,
        bool classAgnosticNms = true)
        => Detect(bgrImage, confidenceThreshold, iouThreshold, classAgnosticNms, out _);

    public (List<DetectionBox> Boxes, double InferenceMs) Detect(
        Mat bgrImage,
        double confidenceThreshold,
        double iouThreshold,
        bool classAgnosticNms,
        out List<DetectionBox> rawCandidates)
    {
        rawCandidates = [];
        if (bgrImage.Empty())
            return ([], 0);

        lock (_lock)
        {
            if (_session == null)
                throw new InvalidOperationException("尚未載入 YOLO ONNX 模型。");

            var sw = Stopwatch.StartNew();
            int origW = bgrImage.Cols;
            int origH = bgrImage.Rows;

            // Letterbox preprocessing
            float scale = Math.Min((float)_inputWidth / origW, (float)_inputHeight / origH);
            int newW = (int)Math.Round(origW * scale);
            int newH = (int)Math.Round(origH * scale);
            float padWf = (_inputWidth - newW) / 2f;
            float padHf = (_inputHeight - newH) / 2f;
            int padTop = (int)Math.Round(padHf - 0.1f);
            int padBottom = (int)Math.Round(padHf + 0.1f);
            int padLeft = (int)Math.Round(padWf - 0.1f);
            int padRight = (int)Math.Round(padWf + 0.1f);

            using var resized = new Mat();
            Cv2.Resize(bgrImage, resized, new Size(newW, newH), 0, 0, InterpolationFlags.Linear);

            using var padded = new Mat();
            Cv2.CopyMakeBorder(resized, padded, padTop, padBottom, padLeft, padRight,
                BorderTypes.Constant, new Scalar(114, 114, 114));

            using var rgb = new Mat();
            Cv2.CvtColor(padded, rgb, ColorConversionCodes.BGR2RGB);

            // Fast byte-to-float CHW conversion
            int area = _inputWidth * _inputHeight;
            var rawBytes = new byte[area * 3];
            Marshal.Copy(rgb.Data, rawBytes, 0, rawBytes.Length);

            const float inv255 = 1f / 255f;
            int gOffset = area;
            int bOffset = area * 2;
            for (int i = 0, p = 0; i < area; i++, p += 3)
            {
                _inputBuffer[i] = rawBytes[p] * inv255;
                _inputBuffer[gOffset + i] = rawBytes[p + 1] * inv255;
                _inputBuffer[bOffset + i] = rawBytes[p + 2] * inv255;
            }

            var tensor = new DenseTensor<float>(_inputBuffer, [1, 3, _inputHeight, _inputWidth]);
            var inputs = new List<NamedOnnxValue> { NamedOnnxValue.CreateFromTensor(_inputName, tensor) };

            using var results = _session.Run(inputs);
            var output = results.First().AsTensor<float>();
            var dims = output.Dimensions;

            const double minThreshold = 0.001;
            var candidates = new List<DetectionBox>();

            if (dims.Length == 3 && dims[1] >= 5 && dims[2] > dims[1])
            {
                // Standard Ultralytics YOLO11/v8 no-NMS output: [1, 4+C, 8400]
                int numAttrs = dims[1];
                int numAnchors = dims[2];
                int numClasses = numAttrs - 4;

                for (int a = 0; a < numAnchors; a++)
                {
                    int bestClass = -1;
                    float bestScore = -1f;

                    for (int c = 0; c < numClasses; c++)
                    {
                        float score = output[0, 4 + c, a];
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestClass = c;
                        }
                    }

                    if (bestClass < 0 || bestScore < minThreshold)
                        continue;

                    string clsName = bestClass < _classNames.Length ? _classNames[bestClass] : $"Class_{bestClass}";

                    float cx = output[0, 0, a];
                    float cy = output[0, 1, a];
                    float bw = output[0, 2, a];
                    float bh = output[0, 3, a];

                    double x1 = Math.Clamp((cx - bw / 2f - padLeft) / scale, 0, origW);
                    double y1 = Math.Clamp((cy - bh / 2f - padTop) / scale, 0, origH);
                    double x2 = Math.Clamp((cx + bw / 2f - padLeft) / scale, 0, origW);
                    double y2 = Math.Clamp((cy + bh / 2f - padTop) / scale, 0, origH);

                    if (x2 <= x1 || y2 <= y1) continue;

                    candidates.Add(new DetectionBox
                    {
                        ClassId = bestClass,
                        ClassName = clsName,
                        Confidence = bestScore,
                        X1 = x1,
                        Y1 = y1,
                        X2 = x2,
                        Y2 = y2
                    });
                }
            }
            else if (dims.Length == 3 && dims[2] == 6)
            {
                // End-to-end NMS output fallback: [1, N, 6] => x1,y1,x2,y2,conf,cls
                int count = dims[1];
                for (int i = 0; i < count; i++)
                {
                    float score = output[0, i, 4];
                    int clsId = (int)Math.Round(output[0, i, 5]);
                    if (score < minThreshold || clsId < 0) continue;
                    string clsName = clsId < _classNames.Length ? _classNames[clsId] : $"Class_{clsId}";

                    double x1 = Math.Clamp((output[0, i, 0] - padLeft) / scale, 0, origW);
                    double y1 = Math.Clamp((output[0, i, 1] - padTop) / scale, 0, origH);
                    double x2 = Math.Clamp((output[0, i, 2] - padLeft) / scale, 0, origW);
                    double y2 = Math.Clamp((output[0, i, 3] - padTop) / scale, 0, origH);
                    if (x2 <= x1 || y2 <= y1) continue;

                    candidates.Add(new DetectionBox
                    {
                        ClassId = clsId,
                        ClassName = clsName,
                        Confidence = score,
                        X1 = x1,
                        Y1 = y1,
                        X2 = x2,
                        Y2 = y2
                    });
                }
            }

            rawCandidates = candidates;
            var thresholded = candidates.Where(c => c.Confidence >= confidenceThreshold).ToList();
            var finalBoxes = ApplyNms(thresholded, iouThreshold, classAgnosticNms);
            for (int i = 0; i < finalBoxes.Count; i++)
                finalBoxes[i].Index = i + 1;

            sw.Stop();
            return (finalBoxes, sw.Elapsed.TotalMilliseconds);
        }
    }

    public static List<DetectionBox> ApplyNms(List<DetectionBox> candidates, double iouThreshold, bool classAgnostic)
    {
        if (candidates.Count == 0) return [];

        var sorted = candidates.OrderByDescending(b => b.Confidence).ToList();
        var kept = new List<DetectionBox>(sorted.Count);

        while (sorted.Count > 0)
        {
            var current = sorted[0];
            kept.Add(current);
            sorted.RemoveAt(0);

            for (int i = sorted.Count - 1; i >= 0; i--)
            {
                if (!classAgnostic && sorted[i].ClassId != current.ClassId)
                    continue;
                if (ComputeIoU(current, sorted[i]) >= iouThreshold)
                    sorted.RemoveAt(i);
            }
        }

        return kept;
    }

    public static double ComputeIoU(DetectionBox a, DetectionBox b)
        => ComputeIoU(a.X1, a.Y1, a.X2, a.Y2, b.X1, b.Y1, b.X2, b.Y2);

    public static double ComputeIoU(double ax1, double ay1, double ax2, double ay2,
                                    double bx1, double by1, double bx2, double by2)
    {
        double interX1 = Math.Max(ax1, bx1);
        double interY1 = Math.Max(ay1, by1);
        double interX2 = Math.Min(ax2, bx2);
        double interY2 = Math.Min(ay2, by2);

        double interW = Math.Max(0, interX2 - interX1);
        double interH = Math.Max(0, interY2 - interY1);
        double interArea = interW * interH;
        if (interArea <= 0) return 0;

        double areaA = Math.Max(0, ax2 - ax1) * Math.Max(0, ay2 - ay1);
        double areaB = Math.Max(0, bx2 - bx1) * Math.Max(0, by2 - by1);
        double union = areaA + areaB - interArea;
        return union > 0 ? interArea / union : 0;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _session?.Dispose();
            _session = null;
        }
    }
}
