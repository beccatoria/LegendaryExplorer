using LegendaryExplorer.Misc;
using LegendaryExplorer.SharedUI;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;

namespace LegendaryExplorer.Tools.LevelEditor;

public partial class LevelEditor
{
    private static readonly Lazy<EditorActorVisibility> SharedIndividualVisibility = new(() => new(
        Path.Combine(AppDirectories.AppDataFolder, "LevelEditor", "HIDDENACTORS")));

    public ICommand ToggleSelectedActorVisibilityCommand { get; private set; }
    public ICommand ShowAllIndividuallyHiddenActorsCommand { get; private set; }

    private void InitializeIndividualVisibility()
    {
        SetIndividualVisibilityStore(_persistRecentSets && !IsBakePreview ? SharedIndividualVisibility.Value : RenderContext.IndividualVisibility);
        Closed += (_, _) => RenderContext.IndividualVisibility.Changed -= IndividualVisibilityChanged;
        ToggleSelectedActorVisibilityCommand = new RelayCommand(ToggleIndividualVisibility,
            parameter => ResolveActionTargets(parameter).Any(CanToggleIndividualVisibility));
        ShowAllIndividuallyHiddenActorsCommand = new GenericCommand(
            () => EditIndividualVisibility(RenderContext.IndividualVisibility.Clear),
            () => CanEditScene && !IsBusy && !RenderContext.IsEditingScene && RenderContext.IndividualVisibility.Count > 0);
    }

    internal void SetIndividualVisibilityStore(EditorActorVisibility visibility)
    {
        RenderContext.IndividualVisibility.Changed -= IndividualVisibilityChanged;
        RenderContext.IndividualVisibility = visibility;
        visibility.Changed += IndividualVisibilityChanged;
        IndividualVisibilityChanged();
    }

    private bool CanToggleIndividualVisibility(ActorProxy actor) => CanEditScene && !IsBusy && !PreviewRefreshInProgress
        && !RenderContext.IsEditingScene && actor is { HasSpatialRepresentation: true } && Actors.Contains(actor);

    private void ToggleIndividualVisibility(object parameter)
    {
        var keys = ResolveActionTargets(parameter).Where(CanToggleIndividualVisibility).Select(actor => actor.IndividualVisibilityKey).ToArray();
        if (keys.Length > 0) EditIndividualVisibility(() => RenderContext.IndividualVisibility.ToggleSelection(keys));
    }

    private void EditIndividualVisibility(Action edit)
    {
        try { edit(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Visibility changed for this session, but could not be saved for next time:\n" + error.Message,
                "Actor visibility", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void IndividualVisibilityChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(IndividualVisibilityChanged); return; }
        foreach (var actor in Actors) actor.NotifyEditorVisibilityChanged();
        RefreshCommandStates();
    }

    private void RemapIndividualVisibility(IReadOnlyDictionary<ActorProxy, string> previous,
        IReadOnlyDictionary<ActorProxy, ActorProxy> replacements)
    {
        var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (actor, key) in previous)
        {
            var current = replacements.GetValueOrDefault(actor, actor);
            keys[key] = Actors.Contains(current) ? current.IndividualVisibilityKey : null;
        }
        EditIndividualVisibility(() => RenderContext.IndividualVisibility.Remap(keys));
    }
}
