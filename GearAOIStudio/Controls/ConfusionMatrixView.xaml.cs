using System.Collections;
using System.Windows;
using System.Windows.Controls;
using GearAOIStudio.Models;

namespace GearAOIStudio.Controls;

public partial class ConfusionMatrixView : UserControl
{
    public static readonly DependencyProperty RowsProperty = DependencyProperty.Register(
        nameof(Rows), typeof(IEnumerable), typeof(ConfusionMatrixView),
        new PropertyMetadata(null));

    public IEnumerable? Rows
    {
        get => (IEnumerable?)GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    public ConfusionMatrixView()
    {
        InitializeComponent();
    }
}
