using System.IO;
using System.Text.Json;
using GearAOIStudio.Models;

namespace GearAOIStudio.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public AppSettings Load()
    {
        try
        {
            var path = AppPaths.SettingsFilePath;
            if (File.Exists(path))
            {
                var json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded != null && loaded.Recipes.Count > 0)
                {
                    // 模型檔案優先使用程式所在目錄下的 models
                    var baseModel = AppPaths.FindModelInBaseDirectory();
                    if (!string.IsNullOrEmpty(baseModel))
                        loaded.ModelPath = baseModel;
                    else if (string.IsNullOrWhiteSpace(loaded.ModelPath) || !File.Exists(loaded.ModelPath))
                        loaded.ModelPath = AppPaths.DefaultModelPath;

                    // 資料集路徑優先使用程式所在目錄下的 dataset
                    loaded.DefaultDatasetPath = AppPaths.DefaultDatasetImagesPath;

                    // 保留使用者對預設配方的編輯內容；缺少的預設配方補回，並附加自訂配方
                    var builtIns = CreateBuiltInRecipes();
                    var builtInIds = builtIns.Select(b => b.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    var loadedById = loaded.Recipes
                        .GroupBy(r => r.Id, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

                    var merged = new List<RecipeSettings>();
                    foreach (var b in builtIns)
                    {
                        if (loadedById.TryGetValue(b.Id, out var saved))
                        {
                            saved.IsBuiltIn = true;
                            merged.Add(saved);
                        }
                        else
                        {
                            merged.Add(b);
                        }
                    }
                    merged.AddRange(loaded.Recipes.Where(r => !builtInIds.Contains(r.Id) && !r.IsBuiltIn));
                    loaded.Recipes = merged;

                    if (!loaded.Recipes.Any(r => r.Id == loaded.ActiveRecipeId))
                        loaded.ActiveRecipeId = builtIns[0].Id;

                    return loaded;
                }
            }
        }
        catch
        {
            // Fall through to default settings.
        }

        return CreateDefaultSettings();
    }

    public void Save(AppSettings settings)
    {
        var path = AppPaths.SettingsFilePath;
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(path, json);
    }

    public static AppSettings CreateDefaultSettings() => new()
    {
        ModelPath = AppPaths.DefaultModelPath,
        UseGpu = false,
        DefaultDatasetPath = AppPaths.DefaultDatasetImagesPath,
        ConfidenceThreshold = 0.25,
        IouThreshold = 0.45,
        ClassAgnosticNms = true,
        EnableSoundAlert = true,
        EnableVisualAlert = true,
        IsDarkTheme = false,
        ActiveRecipeId = "mix-standard",
        Recipes = CreateBuiltInRecipes()
    };

    public static List<RecipeSettings> CreateBuiltInRecipes() =>
    [
        new RecipeSettings
        {
            Id = "mix-standard",
            IsBuiltIn = true,
            Name = "標準雙齒輪組",
            Description = "同時包含 Gear13 一個、Gear14 一個，且不得出現 NGGear 缺齒瑕疵。",
            RequireAtLeastOnePart = true,
            EnableWrongPartDetection = true,
            EnableDefectDetection = true,
            ClassRules =
            [
                new ClassRule { ClassId = 0, ClassName = "Gear13", DisplayName = "13 齒標準齒輪", IsAllowed = true, IsDefectClass = false, MinCount = 1, MaxCount = 1 },
                new ClassRule { ClassId = 1, ClassName = "Gear14", DisplayName = "14 齒標準齒輪", IsAllowed = true, IsDefectClass = false, MinCount = 1, MaxCount = 1 },
                new ClassRule { ClassId = 2, ClassName = "NGGear", DisplayName = "缺齒/瑕疵齒輪", IsAllowed = false, IsDefectClass = true, MinCount = 0, MaxCount = 0 }
            ]
        },
        new RecipeSettings
        {
            Id = "gear13-only",
            IsBuiltIn = true,
            Name = "單顆 Gear13 檢驗",
            Description = "僅允許 Gear13 恰好 1 顆，出現 Gear14 視為錯件混料，出現 NGGear 視為瑕疵。",
            RequireAtLeastOnePart = true,
            EnableWrongPartDetection = true,
            EnableDefectDetection = true,
            ClassRules =
            [
                new ClassRule { ClassId = 0, ClassName = "Gear13", DisplayName = "13 齒標準齒輪", IsAllowed = true, IsDefectClass = false, MinCount = 1, MaxCount = 1 },
                new ClassRule { ClassId = 1, ClassName = "Gear14", DisplayName = "14 齒標準齒輪", IsAllowed = false, IsDefectClass = false, MinCount = 0, MaxCount = 0 },
                new ClassRule { ClassId = 2, ClassName = "NGGear", DisplayName = "缺齒/瑕疵齒輪", IsAllowed = false, IsDefectClass = true, MinCount = 0, MaxCount = 0 }
            ]
        },
        new RecipeSettings
        {
            Id = "gear14-only",
            IsBuiltIn = true,
            Name = "單顆 Gear14 檢驗",
            Description = "僅允許 Gear14 恰好 1 顆，出現 Gear13 視為錯件混料，出現 NGGear 視為瑕疵。",
            RequireAtLeastOnePart = true,
            EnableWrongPartDetection = true,
            EnableDefectDetection = true,
            ClassRules =
            [
                new ClassRule { ClassId = 0, ClassName = "Gear13", DisplayName = "13 齒標準齒輪", IsAllowed = false, IsDefectClass = false, MinCount = 0, MaxCount = 0 },
                new ClassRule { ClassId = 1, ClassName = "Gear14", DisplayName = "14 齒標準齒輪", IsAllowed = true, IsDefectClass = false, MinCount = 1, MaxCount = 1 },
                new ClassRule { ClassId = 2, ClassName = "NGGear", DisplayName = "缺齒/瑕疵齒輪", IsAllowed = false, IsDefectClass = true, MinCount = 0, MaxCount = 0 }
            ]
        },
        new RecipeSettings
        {
            Id = "gear13-pair",
            IsBuiltIn = true,
            Name = "雙顆 Gear13 檢驗",
            Description = "必須恰好包含 2 顆 Gear13，禁止出現 Gear14 或 NGGear。",
            RequireAtLeastOnePart = true,
            EnableWrongPartDetection = true,
            EnableDefectDetection = true,
            ClassRules =
            [
                new ClassRule { ClassId = 0, ClassName = "Gear13", DisplayName = "13 齒標準齒輪", IsAllowed = true, IsDefectClass = false, MinCount = 2, MaxCount = 2 },
                new ClassRule { ClassId = 1, ClassName = "Gear14", DisplayName = "14 齒標準齒輪", IsAllowed = false, IsDefectClass = false, MinCount = 0, MaxCount = 0 },
                new ClassRule { ClassId = 2, ClassName = "NGGear", DisplayName = "缺齒/瑕疵齒輪", IsAllowed = false, IsDefectClass = true, MinCount = 0, MaxCount = 0 }
            ]
        },
        new RecipeSettings
        {
            Id = "defect-only",
            IsBuiltIn = true,
            Name = "寬鬆檢驗",
            Description = "允許任意數量之正常 Gear13/Gear14（至少 1 顆），僅攔截 NGGear 外觀瑕疵。",
            RequireAtLeastOnePart = true,
            EnableWrongPartDetection = false,
            EnableDefectDetection = true,
            ClassRules =
            [
                new ClassRule { ClassId = 0, ClassName = "Gear13", DisplayName = "13 齒標準齒輪", IsAllowed = true, IsDefectClass = false, MinCount = 0, MaxCount = 20 },
                new ClassRule { ClassId = 1, ClassName = "Gear14", DisplayName = "14 齒標準齒輪", IsAllowed = true, IsDefectClass = false, MinCount = 0, MaxCount = 20 },
                new ClassRule { ClassId = 2, ClassName = "NGGear", DisplayName = "缺齒/瑕疵齒輪", IsAllowed = false, IsDefectClass = true, MinCount = 0, MaxCount = 0 }
            ]
        }
    ];
}
