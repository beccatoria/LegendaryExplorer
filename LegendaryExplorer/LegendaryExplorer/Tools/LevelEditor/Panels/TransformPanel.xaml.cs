using System.Windows.Controls;

namespace LegendaryExplorer.Tools.LevelEditor;

public partial class TransformPanel : UserControl
{
    public TransformPanel() => InitializeComponent();
    private LevelEditor Editor => System.Windows.Window.GetWindow(this) as LevelEditor;
    private void CopyLocationCoordinatesButton_Click(object sender, System.Windows.RoutedEventArgs e) => Editor?.CopyLocationCoordinatesButton_Click(sender, e);
    private void PasteLocationCoordinatesButton_Click(object sender, System.Windows.RoutedEventArgs e) => Editor?.PasteLocationCoordinatesButton_Click(sender, e);
    private void CopyRotationCoordinatesButton_Click(object sender, System.Windows.RoutedEventArgs e) => Editor?.CopyRotationCoordinatesButton_Click(sender, e);
    private void PasteRotationCoordinatesButton_Click(object sender, System.Windows.RoutedEventArgs e) => Editor?.PasteRotationCoordinatesButton_Click(sender, e);
}
