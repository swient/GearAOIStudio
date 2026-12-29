using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Navigation;

namespace GearAOIStudio.Views;

public partial class GuideView : UserControl
{
    public GuideView()
    {
        InitializeComponent();
    }

    private void OnHyperlinkNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri)
        {
            UseShellExecute = true
        });
        e.Handled = true;
    }
}
