using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace LegendaryExplorer.Tools.LevelEditor;

public partial class LevelEditor
{
    private readonly LevelEditorOperationQueue _sceneOperations = new();
    private readonly HashSet<OpenLevelFile> PreparingFiles = [];
    private readonly Action<string, Exception> loadErrorReporter;

    // Replacement requests cancel earlier loads, then wait for their workers to release
    // the shared renderer before unloading or publishing another scene.
    private async Task RunSceneOperationAsync(bool replace, string description, Func<CancellationToken, Task> operation)
    {
        Dispatcher.VerifyAccess();
        SetBusy(description);
        try
        {
            await _sceneOperations.RunAsync(replace, async token =>
            {
                using var guard = new RenderGuard(this);
                await operation(token);
            });
        }
        // Lightmass Baker owns its private preview window and closes it if loading fails.
        catch (Exception exception) when (!IsBakePreview)
        {
            StatusBar_LeftMostText.Text = description + " failed";
            ReportLoadFailure(description, exception);
        }
        finally
        {
            EndBusy();
            IsBusyTaskbar = false;
            if (!PreviewClosed && (PendingPreviewUpdates.HasUpdates || PreviewShaderPreparationRequested)) PreviewUpdateTimer.Start();
        }
    }

    private void ReportLoadFailure(string description, Exception exception)
    {
        if (loadErrorReporter is not null) loadErrorReporter(description, exception);
        else MessageBox.Show(this, $"{description}:\n{exception.Message}", "Level Editor", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
