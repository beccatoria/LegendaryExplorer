using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Threading;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Xceed.Wpf.Toolkit;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class LevelEditorLayoutTests
{
    [TestMethod]
    public void RedesignedLayout_ConstructsWithCustomControlsAndOriginalLightingDefaults()
    {
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var application = System.Windows.Application.Current ?? new System.Windows.Application();
                application.Resources = (System.Windows.ResourceDictionary)System.Windows.Application.LoadComponent(
                    new Uri("/LegendaryExplorer;component/AppResources.xaml", UriKind.Relative));
                var editor = new LegendaryExplorer.Tools.LevelEditor.LevelEditor(false, persistRecentSets: false);
                foreach (string name in new[] { "SceneViewer", "MeshExportsList", "ActorFilter_TextBox", "Goto_TextBox",
                    "DisplayFilters_Menu", "ActorTransformPanel", "WelcomePanel", "Recents_MenuItem", "UndoButton", "RedoButton" })
                {
                    Assert.IsNotNull(editor.FindName(name), name);
                }
                Assert.IsTrue(editor.RenderContext.UseGameShaders);
                Assert.AreSame(editor.UndoCommand, ((HistoryButton)editor.FindName("UndoButton")).Command);
                Assert.AreSame(editor.RedoCommand, ((HistoryButton)editor.FindName("RedoButton")).Command);
                Assert.AreEqual(ViewportLightingMode.Level, editor.LightingMode);
                Assert.IsTrue(editor.UseDynamicLighting);
                Assert.IsTrue(editor.UseLightMaps);
                Assert.HasCount(2, editor.ActorsView.GroupDescriptions);
                editor.GroupActorsByCategory = true;
                Assert.HasCount(2, editor.ActorsView.GroupDescriptions);
                editor.GroupActorsByCategory = false;
                Assert.HasCount(1, editor.ActorsView.GroupDescriptions);
                foreach (Control control in new Control[] { new CheckBox(), new RadioButton(), new Button(), new ToggleButton(),
                    new Menu(), new MenuItem(), new ContextMenu(),
                    new SingleUpDown(), new IntegerUpDown() })
                {
                    control.Style = (Style)editor.FindResource(control.GetType());
                    Assert.AreEqual(Color.FromRgb(0xE2, 0xE2, 0xE2), ((SolidColorBrush)control.Foreground).Color, control.GetType().Name);
                    control.ApplyTemplate();
                    if (control is ButtonBase)
                        Assert.IsNotNull(control.Template, control.GetType().Name);
                }
                // Combo boxes use the app/Windows theme, so test the real level selector for
                // readable contrast instead of requiring the editor's fixed text color on a detached control.
                var placementPanel = FindLogicalChild<PlaceActorsPanel>(editor);
                Assert.IsNotNull(placementPanel);
                ((DockPanel)placementPanel.Content).IsEnabled = true;
                var levelSelector = FindLogicalChild<ComboBox>(placementPanel);
                Assert.IsNotNull(levelSelector);
                levelSelector.Measure(new Size(240, 30));
                levelSelector.ApplyTemplate();
                Assert.IsNotNull(levelSelector.Template);
                Assert.IsInstanceOfType<SolidColorBrush>(levelSelector.Foreground);
                Color foreground = ((SolidColorBrush)levelSelector.Foreground).Color;
                Color[] backgrounds = levelSelector.Background switch
                {
                    SolidColorBrush brush => [brush.Color],
                    GradientBrush brush => brush.GradientStops.Select(stop => stop.Color).ToArray(),
                    _ => throw new AssertFailedException($"Unsupported level-selector background: {levelSelector.Background}")
                };
                foreach (Color background in backgrounds)
                {
                    double light = Math.Max(Luminance(foreground), Luminance(background));
                    double dark = Math.Min(Luminance(foreground), Luminance(background));
                    Assert.IsTrue((light + 0.05) / (dark + 0.05) >= 4.5,
                        $"The Place Actors level selector must be readable: {foreground} on {background}.");
                }
                var transformPanel = (TransformPanel)editor.FindName("ActorTransformPanel");
                var numericInput = (SingleUpDown)transformPanel.FindName("xPosUpDown");
                Assert.AreEqual(Color.FromRgb(0x1D, 0x1D, 0x1D), ((SolidColorBrush)numericInput.Background).Color);
                Assert.IsTrue(numericInput.ShowButtonSpinner);
                numericInput.ApplyTemplate();
                var spinner = (ButtonSpinner)numericInput.Template.FindName("PART_Spinner", numericInput);
                Assert.IsNotNull(spinner);
                spinner.ApplyTemplate();
                Assert.IsNotNull(spinner.Template.FindName("PART_IncreaseButton", spinner));
                Assert.IsNotNull(spinner.Template.FindName("PART_DecreaseButton", spinner));
                Assert.AreEqual(SelectionMode.Extended, ((ListBox)editor.FindName("MeshExportsList")).SelectionMode);
                Assert.IsNotNull(editor.GroupSelectedActorsCommand);
                Assert.IsNotNull(editor.TransformNudgeCommand);
                Assert.IsNotNull(editor.PasteActorCommand);
                var welcome = (WelcomePanel)editor.FindName("WelcomePanel");
                Assert.AreEqual(Color.FromRgb(0x1D, 0x1D, 0x1D), ((SolidColorBrush)((Border)welcome.Content).Background).Color);
                var menu = new ContextMenu { Style = (Style)editor.FindResource(typeof(ContextMenu)) };
                menu.ApplyTemplate();
                Assert.IsNotNull(menu.Template);
                var menuEntry = new MenuItem { Header = "Open in Package Editor", InputGestureText = "Ctrl+G",
                    Style = (Style)editor.FindResource(typeof(MenuItem)) };
                menuEntry.ApplyTemplate();
                Assert.IsNotNull(menuEntry.Template.FindName("Surface", menuEntry));
                foreach (string name in new[] { "xPosUpDown", "yPosUpDown", "zPosUpDown", "rollUpDown", "pitchUpDown", "yawUpDown", "scaleUpDown" })
                    Assert.IsNotNull(transformPanel.FindName(name), name);
                Assert.IsNotNull(editor.FindName("LevelLightingMenuItem"));
                Assert.IsNotNull(editor.FindName("NeutralLightingMenuItem"));
                Assert.IsNotNull(editor.FindName("PreviewLightingMenuItem"));
                Assert.IsNotNull(editor.FindName("UnlitMenuItem"));
                Assert.IsNotNull(editor.GetType().GetProperty(nameof(editor.ShowSelectionOutline)));
                foreach (string name in new[] { "CameraCoordinatesReadout", "RenderDistanceInput" })
                    Assert.IsNotNull(editor.FindName(name), name);
                Assert.IsTrue(editor.RenderContext.GetCategoryState("Cinematics").IsVisible);
                Assert.IsTrue(editor.RenderContext.GetCategoryState("Audio").IsVisible);
                var distance = (IntegerUpDown)editor.FindName("RenderDistanceInput");
                distance.Value = 12345;
                Assert.AreEqual(12345, editor.RenderDistance);
                Assert.AreEqual(12345, editor.RenderContext.RenderDistance);
                editor.ShowCameraCoordinates = true;
                var surface = (FrameworkElement)editor.Content;
                surface.Measure(new Size(1600, 1000));
                surface.Arrange(new Rect(0, 0, 1600, 1000));
                surface.UpdateLayout();
                foreach (string name in new[] { "CameraCoordinatesReadout", "RenderDistanceInput" })
                    Assert.IsGreaterThan(0d, ((FrameworkElement)editor.FindName(name)).ActualWidth, name);
                string artifactDirectory = Environment.GetEnvironmentVariable("LEX_LEVEL_EDITOR_ARTIFACT_DIRECTORY");
                if (!string.IsNullOrWhiteSpace(artifactDirectory))
                {
                    var bitmap = new RenderTargetBitmap(1600, 1000, 96, 96, PixelFormats.Pbgra32);
                    bitmap.Render(surface);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var output = File.Create(Path.Combine(artifactDirectory, "LevelEditor-Controls-Layout.png"));
                    encoder.Save(output);
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new AssertFailedException($"Level Editor layout construction failed: {failure}", failure);
    }
    private static T FindLogicalChild<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is T match) return match;
            if (child is DependencyObject dependency && FindLogicalChild<T>(dependency) is { } descendant) return descendant;
        }
        return null;
    }

    private static double Luminance(Color color)
    {
        static double Linear(byte channel)
        {
            double value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }}
