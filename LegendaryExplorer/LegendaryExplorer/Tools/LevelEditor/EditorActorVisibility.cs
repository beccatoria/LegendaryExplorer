using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace LegendaryExplorer.Tools.LevelEditor;

/// <summary>Individual editor hides, independent of category filters and game properties.</summary>
internal sealed class EditorActorVisibility
{
    private readonly HashSet<string> hidden = new(StringComparer.OrdinalIgnoreCase);
    private readonly object sync = new();
    private readonly string settingsPath;
    internal event Action Changed;

    internal EditorActorVisibility(string settingsPath = null)
    {
        this.settingsPath = settingsPath;
        if (settingsPath is null || !File.Exists(settingsPath)) return;
        try
        {
            var keys = JsonConvert.DeserializeObject<List<string>>(File.ReadAllText(settingsPath));
            if (keys is not null) hidden.UnionWith(keys.Where(IsPersistentKey));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Debug.WriteLine($"Could not read individual actor visibility: {error}");
        }
    }

    internal int Count { get { lock (sync) return hidden.Count; } }
    internal bool IsHidden(string key) { lock (sync) return hidden.Contains(key); }

    internal void Toggle(string key) => Change(() => hidden.Remove(key) || hidden.Add(key));
    internal void ToggleSelection(IReadOnlyList<string> keys) => Change(() =>
    {
        if (keys.Count == 0) return false;
        bool show = keys.All(hidden.Contains);
        foreach (string key in keys)
        {
            if (show) hidden.Remove(key);
            else hidden.Add(key);
        }
        return true;
    });
    internal void Clear() => Change(() => { bool changed = hidden.Count > 0; hidden.Clear(); return changed; });

    /// <summary>Commit can give a draft an export, move an actor, or permanently remove it.</summary>
    internal void Remap(IReadOnlyDictionary<string, string> replacements) => Change(() =>
    {
        var changed = replacements.Where(pair => hidden.Contains(pair.Key) && !StringComparer.OrdinalIgnoreCase.Equals(pair.Key, pair.Value)).ToList();
        foreach (var pair in changed) hidden.Remove(pair.Key);
        foreach (var pair in changed) if (pair.Value is not null) hidden.Add(pair.Value);
        return changed.Count > 0;
    });

    internal void CopyFile(string original, string destination) => Change(() =>
    {
        string prefix = original + "|";
        var copied = hidden.Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(key => destination + key[original.Length..]).ToList();
        bool changed = false;
        foreach (string key in copied) changed |= hidden.Add(key);
        return changed;
    });

    private void Change(Func<bool> edit)
    {
        bool changed;
        try
        {
            lock (sync)
            {
                changed = edit();
                if (changed && settingsPath is not null) Save();
            }
        }
        finally { Changed?.Invoke(); }
    }

    private static bool IsPersistentKey(string key) => key is not null && key.LastIndexOf('|') is > 0 and var separator
        && int.TryParse(key.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int index) && index > 0;

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(settingsPath))!);
        string temporary = settingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonConvert.SerializeObject(hidden.Where(IsPersistentKey).Order(StringComparer.OrdinalIgnoreCase), Formatting.Indented));
            File.Move(temporary, settingsPath, overwrite: true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
