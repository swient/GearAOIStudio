using System.Windows;
using System.Windows.Controls;
using GearAOIStudio.ViewModels;
using Wpf.Ui.Controls;

namespace GearAOIStudio;

public partial class MainWindow : FluentWindow
{
    private readonly MainViewModel _viewModel;
    private readonly RadioButton[] _navButtons;

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        _navButtons = [NavSingle, NavBatch, NavLive, NavEval, NavStats, NavSettings, NavGuide];
        Closed += (_, _) => _viewModel.Dispose();
    }

    private async void OnNavClick(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton clicked || clicked.Tag is not string tag) return;

        // 離開設定頁前確認是否捨棄尚未儲存的配方變更
        if (tag != "settings" && _viewModel.SelectedPageTag == "settings"
            && _viewModel.SettingsVm.SelectedRecipe?.HasUnsavedChanges == true)
        {
            if (!await _viewModel.SettingsVm.ConfirmDiscardUnsavedChangesAsync("離開設定頁"))
            {
                clicked.IsChecked = false;
                NavSettings.IsChecked = true;
                return;
            }
            _viewModel.SettingsVm.DiscardUnsavedChanges();
        }

        foreach (var btn in _navButtons)
            btn.IsChecked = ReferenceEquals(btn, clicked);

        // Stop camera cleanly if leaving live page
        if (tag != "live" && _viewModel.LiveVm.IsRunning)
            _viewModel.LiveVm.StopCapture();

        ViewSingle.Visibility = tag == "single" ? Visibility.Visible : Visibility.Collapsed;
        ViewBatch.Visibility = tag == "batch" ? Visibility.Visible : Visibility.Collapsed;
        ViewLive.Visibility = tag == "live" ? Visibility.Visible : Visibility.Collapsed;
        ViewEval.Visibility = tag == "eval" ? Visibility.Visible : Visibility.Collapsed;
        ViewStats.Visibility = tag == "stats" ? Visibility.Visible : Visibility.Collapsed;
        ViewSettings.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;
        ViewGuide.Visibility = tag == "guide" ? Visibility.Visible : Visibility.Collapsed;

        if (tag == "stats")
            _viewModel.StatisticsVm.Refresh();

        _viewModel.SelectedPageTag = tag;
    }
}
