using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GearAOIStudio.Models;

namespace GearAOIStudio.ViewModels;

public partial class EditableClassRule : ObservableObject
{
    public int ClassId { get; set; }
    public string ClassName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    [ObservableProperty] private bool _isAllowed;
    [ObservableProperty] private bool _isDefectClass;
    [ObservableProperty] private int _minCount;
    [ObservableProperty] private int _maxCount;

    public static EditableClassRule FromModel(ClassRule r) => new()
    {
        ClassId = r.ClassId,
        ClassName = r.ClassName,
        DisplayName = r.DisplayName,
        IsAllowed = r.IsAllowed,
        IsDefectClass = r.IsDefectClass,
        MinCount = r.MinCount,
        MaxCount = r.MaxCount
    };

    public ClassRule ToModel() => new()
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

public partial class SettingsViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private bool _suppressDirty;
    private bool _revertingSelection;

    public ObservableCollection<RecipeSettings> Recipes => _main.Recipes;
    public ObservableCollection<EditableClassRule> EditableClassRules { get; } = [];

    [ObservableProperty] private RecipeSettings? _selectedRecipe;
    [ObservableProperty] private bool _isSelectedRecipeEditable;
    [ObservableProperty] private bool _isSelectedRecipeBuiltIn;
    [ObservableProperty] private bool _isSelectedRecipeDeletable;
    [ObservableProperty] private bool _isDirty;
    [ObservableProperty] private bool _canResetToDefault;
    [ObservableProperty] private string _recipeName = string.Empty;
    [ObservableProperty] private string _recipeDescription = string.Empty;
    [ObservableProperty] private bool _requireAtLeastOnePart = true;
    [ObservableProperty] private bool _enableWrongPartDetection = true;
    [ObservableProperty] private bool _enableDefectDetection = true;

    public SettingsViewModel(MainViewModel main)
    {
        _main = main;
        SelectedRecipe = _main.ActiveRecipe;
        foreach (var r in Recipes)
            r.IsCustomized = !r.IsBuiltIn || !MatchesDefault(r);
    }

    partial void OnSelectedRecipeChanged(RecipeSettings? oldValue, RecipeSettings? newValue)
    {
        if (_revertingSelection) return;

        // 切換前若有尚未儲存的變更，先還原選取並以對話框確認
        if (oldValue is { HasUnsavedChanges: true })
        {
            var target = newValue;
            Application.Current?.Dispatcher.BeginInvoke(async () =>
            {
                _revertingSelection = true;
                SelectedRecipe = oldValue;
                _revertingSelection = false;

                if (!await ConfirmDiscardAsync(oldValue, "切換配方")) return;
                if (target == null) return;

                _revertingSelection = true;
                SelectedRecipe = target;
                _revertingSelection = false;
                LoadRecipeFields(target);
            });
            return;
        }

        if (newValue == null) return;
        LoadRecipeFields(newValue);
    }

    private void LoadRecipeFields(RecipeSettings value)
    {
        _suppressDirty = true;
        RecipeName = value.Name;
        RecipeDescription = value.Description;
        RequireAtLeastOnePart = value.RequireAtLeastOnePart;
        EnableWrongPartDetection = value.EnableWrongPartDetection;
        EnableDefectDetection = value.EnableDefectDetection;

        EditableClassRules.Clear();
        foreach (var r in value.ClassRules.OrderBy(c => c.ClassId))
        {
            var rule = EditableClassRule.FromModel(r);
            rule.PropertyChanged += OnRulePropertyChanged;
            EditableClassRules.Add(rule);
        }
        _suppressDirty = false;

        IsDirty = false;
        value.HasUnsavedChanges = false;
        SyncActiveState();
        UpdateCanReset();
    }

    private async Task<bool> ConfirmDiscardAsync(RecipeSettings recipe, string consequence)
    {
        if (!recipe.HasUnsavedChanges) return true;

        var dialog = new Wpf.Ui.Controls.MessageBox
        {
            Title = "尚未儲存的變更",
            Content = $"配方「{recipe.Name}」有尚未儲存的變更，\n{consequence}將捨棄這些變更，是否確定捨棄？",
            PrimaryButtonText = "捨棄",
            CloseButtonText = "取消",
            PrimaryButtonAppearance = Wpf.Ui.Controls.ControlAppearance.Danger,
            CloseButtonAppearance = Wpf.Ui.Controls.ControlAppearance.Secondary
        };

        var result = await dialog.ShowDialogAsync();
        if (result != Wpf.Ui.Controls.MessageBoxResult.Primary) return false;

        recipe.HasUnsavedChanges = false;
        recipe.IsCustomized = !recipe.IsBuiltIn || !MatchesDefault(recipe);
        return true;
    }

    /// <summary>確認是否捨棄目前配方尚未儲存的變更；回傳 true 表示可繼續操作。</summary>
    public Task<bool> ConfirmDiscardUnsavedChangesAsync(string consequence)
        => SelectedRecipe == null ? Task.FromResult(true) : ConfirmDiscardAsync(SelectedRecipe, consequence);

    /// <summary>捨棄目前配方尚未儲存的編輯內容，重新載入已儲存的設定。</summary>
    public void DiscardUnsavedChanges()
    {
        if (SelectedRecipe == null) return;
        LoadRecipeFields(SelectedRecipe);
    }

    private void OnRulePropertyChanged(object? sender, PropertyChangedEventArgs e) => MarkDirty();

    private void MarkDirty()
    {
        if (_suppressDirty) return;

        bool modified = IsRecipeModified();
        IsDirty = modified;
        if (SelectedRecipe != null)
            SelectedRecipe.HasUnsavedChanges = modified;
        UpdateCanReset();
    }

    /// <summary>比對編輯區目前內容與已儲存的配方內容是否不同。</summary>
    private bool IsRecipeModified()
    {
        var recipe = SelectedRecipe;
        if (recipe == null) return false;

        var uiName = string.IsNullOrWhiteSpace(RecipeName) ? "未命名配方" : RecipeName.Trim();
        if (uiName != recipe.Name) return true;
        if (RecipeDescription.Trim() != recipe.Description) return true;
        if (RequireAtLeastOnePart != recipe.RequireAtLeastOnePart) return true;
        if (EnableWrongPartDetection != recipe.EnableWrongPartDetection) return true;
        if (EnableDefectDetection != recipe.EnableDefectDetection) return true;

        var currentRules = EditableClassRules.Select(e => e.ToModel()).OrderBy(c => c.ClassId).ToList();
        var savedRules = recipe.ClassRules.OrderBy(c => c.ClassId).ToList();
        if (currentRules.Count != savedRules.Count) return true;

        for (int i = 0; i < currentRules.Count; i++)
        {
            var a = currentRules[i];
            var b = savedRules[i];
            if (a.ClassId != b.ClassId || a.IsAllowed != b.IsAllowed || a.IsDefectClass != b.IsDefectClass ||
                a.MinCount != b.MinCount || a.MaxCount != b.MaxCount)
                return true;
        }
        return false;
    }

    private void UpdateCanReset()
    {
        if (SelectedRecipe == null)
        {
            CanResetToDefault = false;
            return;
        }

        bool isDefault = MatchesDefault(SelectedRecipe);
        CanResetToDefault = SelectedRecipe.IsBuiltIn && !isDefault;
        SelectedRecipe.IsCustomized = !SelectedRecipe.IsBuiltIn || !isDefault;
    }

    /// <summary>比對配方內容與預設值是否相同；選取中的配方以編輯區目前內容為準。</summary>
    private bool MatchesDefault(RecipeSettings recipe)
    {
        if (!recipe.IsBuiltIn) return false;

        var def = Services.SettingsService.CreateBuiltInRecipes()
            .FirstOrDefault(r => r.Id == recipe.Id);
        if (def == null) return false;

        bool isSelected = ReferenceEquals(recipe, SelectedRecipe);

        string name = isSelected
            ? (string.IsNullOrWhiteSpace(RecipeName) ? "未命名配方" : RecipeName.Trim())
            : recipe.Name.Trim();
        string desc = isSelected ? RecipeDescription.Trim() : recipe.Description.Trim();
        bool requirePart = isSelected ? RequireAtLeastOnePart : recipe.RequireAtLeastOnePart;
        bool wrongPart = isSelected ? EnableWrongPartDetection : recipe.EnableWrongPartDetection;
        bool defect = isSelected ? EnableDefectDetection : recipe.EnableDefectDetection;

        if (name != def.Name) return false;
        if (desc != def.Description.Trim()) return false;
        if (requirePart != def.RequireAtLeastOnePart) return false;
        if (wrongPart != def.EnableWrongPartDetection) return false;
        if (defect != def.EnableDefectDetection) return false;

        var currentRules = (isSelected
                ? EditableClassRules.Select(e => e.ToModel())
                : recipe.ClassRules)
            .OrderBy(c => c.ClassId)
            .ToList();
        var defaultRules = def.ClassRules.OrderBy(c => c.ClassId).ToList();
        if (currentRules.Count != defaultRules.Count) return false;

        for (int i = 0; i < currentRules.Count; i++)
        {
            var a = currentRules[i];
            var b = defaultRules[i];
            if (a.ClassId != b.ClassId || a.IsAllowed != b.IsAllowed || a.IsDefectClass != b.IsDefectClass ||
                a.MinCount != b.MinCount || a.MaxCount != b.MaxCount)
                return false;
        }
        return true;
    }

    partial void OnRecipeNameChanged(string value) => MarkDirty();
    partial void OnRecipeDescriptionChanged(string value) => MarkDirty();
    partial void OnRequireAtLeastOnePartChanged(bool value) => MarkDirty();
    partial void OnEnableWrongPartDetectionChanged(bool value) => MarkDirty();
    partial void OnEnableDefectDetectionChanged(bool value) => MarkDirty();

    public void SyncActiveState()
    {
        if (SelectedRecipe == null) return;
        IsSelectedRecipeEditable = true;
        IsSelectedRecipeBuiltIn = SelectedRecipe.IsBuiltIn;
        IsSelectedRecipeDeletable = !SelectedRecipe.IsBuiltIn;
    }

    private void CommitRecipeEdits()
    {
        if (SelectedRecipe == null) return;

        SelectedRecipe.Name = string.IsNullOrWhiteSpace(RecipeName) ? "未命名配方" : RecipeName.Trim();
        SelectedRecipe.Description = RecipeDescription.Trim();
        SelectedRecipe.RequireAtLeastOnePart = RequireAtLeastOnePart;
        SelectedRecipe.EnableWrongPartDetection = EnableWrongPartDetection;
        SelectedRecipe.EnableDefectDetection = EnableDefectDetection;
        SelectedRecipe.ClassRules = EditableClassRules.Select(e => e.ToModel()).ToList();
    }

    private void RefreshRecipeDisplay()
    {
        if (SelectedRecipe == null) return;
        SelectedRecipe.NotifyDisplayChanged();
    }

    [RelayCommand]
    private void Save()
    {
        if (SelectedRecipe == null) return;

        CommitRecipeEdits();
        RefreshRecipeDisplay();
        _main.SaveSettings();
        SelectedRecipe.HasUnsavedChanges = false;
        IsDirty = false;
        _main.StatusBarMessage = $"已儲存設定：{SelectedRecipe.Name}";
    }

    [RelayCommand]
    private void Apply()
    {
        if (SelectedRecipe == null) return;

        CommitRecipeEdits();
        RefreshRecipeDisplay();
        _main.ActiveRecipe = SelectedRecipe;
        _main.ApplySettingsAndReEvaluate();
        _main.EvaluationVm.RefreshWithActiveRecipe();
        SelectedRecipe.HasUnsavedChanges = false;
        IsDirty = false;
        _main.StatusBarMessage = $"已儲存並套用條件：{SelectedRecipe.Name}";
    }

    [RelayCommand]
    private async Task AddRecipeAsync()
    {
        if (SelectedRecipe != null)
        {
            if (!await ConfirmDiscardAsync(SelectedRecipe, "新增配方"))
                return;
            LoadRecipeFields(SelectedRecipe);
        }

        // 以標準配方規則作為新配方預設內容
        var recipe = Services.SettingsService.CreateBuiltInRecipes()[0].Clone();
        recipe.Id = $"custom-{Guid.NewGuid():N}"[..16];
        recipe.IsBuiltIn = false;
        recipe.IsActive = false;

        var baseName = "自訂配方";
        var name = baseName;
        int i = 2;
        while (Recipes.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)))
            name = $"{baseName} {i++}";
        recipe.Name = name;
        recipe.Description = "自訂說明";

        Recipes.Add(recipe);
        SelectedRecipe = recipe;
        _main.SaveSettings();
        recipe.HasUnsavedChanges = false;
        IsDirty = false;
        _main.StatusBarMessage = $"已新增自訂配方：{name}";
    }

    [RelayCommand]
    private void DeleteRecipe()
    {
        if (SelectedRecipe == null) return;
        if (SelectedRecipe.IsBuiltIn)
        {
            _main.StatusBarMessage = "系統預設配方受保護，無法刪除。";
            return;
        }
        if (Recipes.Count <= 1)
        {
            _main.StatusBarMessage = "系統至少需保留一組檢測配方。";
            return;
        }
        var toRemove = SelectedRecipe;
        toRemove.HasUnsavedChanges = false;
        Recipes.Remove(toRemove);
        SelectedRecipe = Recipes[0];
        _main.ActiveRecipe = SelectedRecipe;
        _main.ApplySettingsAndReEvaluate();
        _main.StatusBarMessage = $"已刪除自訂配方：{toRemove.Name}";
    }

    /// <summary>還原目前選取的預設配方內容（自訂配方無法還原）。</summary>
    [RelayCommand]
    private void ResetDefaults()
    {
        if (SelectedRecipe == null || !SelectedRecipe.IsBuiltIn) return;

        var def = Services.SettingsService.CreateBuiltInRecipes()
            .FirstOrDefault(r => r.Id == SelectedRecipe.Id);
        if (def == null) return;

        SelectedRecipe.Name = def.Name;
        SelectedRecipe.Description = def.Description;
        SelectedRecipe.RequireAtLeastOnePart = def.RequireAtLeastOnePart;
        SelectedRecipe.EnableWrongPartDetection = def.EnableWrongPartDetection;
        SelectedRecipe.EnableDefectDetection = def.EnableDefectDetection;
        SelectedRecipe.ClassRules = def.ClassRules.Select(c => c.Clone()).ToList();

        LoadRecipeFields(SelectedRecipe);
        SelectedRecipe.NotifyDisplayChanged();
        _main.ApplySettingsAndReEvaluate();
        SelectedRecipe.HasUnsavedChanges = false;
        IsDirty = false;
        _main.StatusBarMessage = $"已還原並儲存預設配方「{SelectedRecipe.Name}」";
    }
}
