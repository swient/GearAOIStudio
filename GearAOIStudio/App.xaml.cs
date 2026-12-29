using System.Windows;
using Wpf.Ui.Appearance;

namespace GearAOIStudio;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ApplicationThemeManager.Apply(ApplicationTheme.Light);

        DispatcherUnhandledException += (_, args) =>
        {
            MessageBox.Show(
                $"系統發生未預期的錯誤：\n{args.Exception.Message}",
                "Gear AOI Studio 錯誤",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };
    }
}
