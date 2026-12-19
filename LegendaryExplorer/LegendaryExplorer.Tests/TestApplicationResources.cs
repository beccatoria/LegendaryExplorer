using System;
using System.Windows;
using System.Windows.Media.Imaging;

namespace LegendaryExplorer.Tests;

internal static class TestApplicationResources
{
    internal static ResourceDictionary Load()
    {
        var resources = (ResourceDictionary)Application.LoadComponent(new Uri("/LegendaryExplorer;component/AppResources.xaml", UriKind.Relative));
        // Application-root image URIs otherwise point at testhost.exe. Freeze them for the tests' separate UI threads.
        foreach (var (key, file) in new[]
        {
            ("me1gameicon", "ME1_48.ico"), ("me2gameicon", "ME2_48.ico"), ("me3gameicon", "ME3_48.ico"),
            ("le1gameicon", "LE1_icon.ico"), ("le2gameicon", "LE2_icon.ico"), ("le3gameicon", "LE3_icon.ico"),
            ("lmpgameicon", "LMP_icon.ico"), ("unknowngameicon", "Unknown_48.ico"), ("udkgameicon", "UDK_48.ico")
        })
        {
            var image = new BitmapImage(new Uri($"pack://application:,,,/LegendaryExplorer;component/Resources/Images/GameIcons/{file}"));
            image.Freeze();
            resources[key] = image;
        }
        return resources;
    }
}
