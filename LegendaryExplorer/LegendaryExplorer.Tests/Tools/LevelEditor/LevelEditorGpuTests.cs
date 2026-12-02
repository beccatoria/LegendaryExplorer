using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using LegendaryExplorerCore;
using LegendaryExplorerCore.Packages;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using EditorWindow = LegendaryExplorer.Tools.LevelEditor.LevelEditor;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class LevelEditorGpuTests
{
    public TestContext TestContext { get; set; }
    [ClassInitialize]
    public static void Initialize(TestContext _) => LegendaryExplorerCoreLib.InitLib(TaskScheduler.Default);

    [TestMethod]
    [TestCategory("GPU")]
    public async Task FreighterGpu_LoadRenderUpdateReloadAndCancelReleaseSceneResources()
    {
        string directory = Environment.GetEnvironmentVariable("LEX_LEVEL_EDITOR_TEST_DIRECTORY");
        if (Environment.GetEnvironmentVariable("LEX_LEVEL_EDITOR_GPU") != "1" || string.IsNullOrWhiteSpace(directory))
            Assert.Inconclusive("Set LEX_LEVEL_EDITOR_GPU=1 and LEX_LEVEL_EDITOR_TEST_DIRECTORY for the opt-in hardware test.");
        directory = Path.GetFullPath(directory);
        string freighter = Path.Combine(directory, "BioD_Freighter.pcc");
        string cargo = Path.Combine(directory, "BioD_Freighter_CargoBay.pcc");
        bool oldTracking = SharpDX.Configuration.EnableObjectTracking;
        bool oldThreadTracking = SharpDX.Configuration.UseThreadStaticObjectTracking;
        SharpDX.Configuration.EnableObjectTracking = true;
        SharpDX.Configuration.UseThreadStaticObjectTracking = false;
        try
        {
        await LevelEditorTestHost.RunAsync(async editor =>
        {
            EnsureDefaultTexture();
            var context = editor.RenderContext;
            context.CreateResources();
            context.ShowDebugStatsOverlay = false;
            var target = new Texture2D(context.Device, new Texture2DDescription
            {
                Width = 640, Height = 360, MipLevels = 1, ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm, SampleDescription = new SampleDescription(1, 0),
                BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource, Usage = ResourceUsage.Default
            });
            context.CreateSizeDependentResources(640, 360, target);
            context.RenderScene += typeof(EditorWindow).GetMethod("RenderScene", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate<EventHandler>(editor);
            context.UpdateScene += typeof(EditorWindow).GetMethod("UpdateScene", BindingFlags.Instance | BindingFlags.NonPublic)
                .CreateDelegate<EventHandler<float>>(editor);

            // The second replacement cancels the first, including work already inside a GPU constructor.
            var firstLoad = editor.LoadFileAsync(freighter);
            var replacingLoad = editor.LoadFileAsync(cargo);
            await Task.WhenAll(firstLoad, replacingLoad);
            Assert.HasCount(1, editor.OpenFiles);
            Assert.AreEqual(cargo, editor.OpenFiles[0].FilePath, ignoreCase: true);
            Assert.AreEqual(editor.Actors.Count, context.DrawList_3D.Count);
            TestContext.WriteLine($"Overlapping replacement retained only CargoBay: {editor.Actors.Count} actors.");

            await LevelEditorTestHost.AddLevel(editor, freighter);
            Assert.HasCount(2, editor.OpenFiles);
            editor.ObjectRenderMode = ObjectRenderMode.Full;
            editor.IsOrthographicView = true;
            context.Camera.Position = new Vector3(-50.293232f, 6543.474f, 40000);
            context.Camera.OrthoWidth = 9606.514f;
            editor.RenderDistance = 0;
            for (int i = 0; i < 5; i++) { context.Update(1f / 60); context.Render(); }
            long started = Stopwatch.GetTimestamp();
            for (int i = 0; i < 8; i++) { context.Update(1f / 60); context.Render(); }
            byte[] pixels = ReadPixels(context, target);
            Assert.IsNull(context.ErrorText, context.ErrorText);
            TestContext.WriteLine($"Both packages: {editor.Actors.Count} actors, {context.GetLights(out _).Length} lights; 8 hardware render submissions plus GPU readback: {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F2} ms at 640x360. This is not interactive FPS.");
            AssertCentralGeometry(pixels, 640, 360);
            string artifactDirectory = Environment.GetEnvironmentVariable("LEX_LEVEL_EDITOR_ARTIFACT_DIRECTORY") ?? TestContext.TestRunDirectory;
            Directory.CreateDirectory(artifactDirectory);
            string image = Path.Combine(artifactDirectory, "LevelEditor-Freighter-GPU.png");
            var bitmap = BitmapSource.Create(640, 360, 96, 96, PixelFormats.Bgra32, null, pixels, 640 * 4);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(image)) encoder.Save(stream);
            TestContext.AddResultFile(image);

            var file = editor.OpenFiles.Single(f => string.Equals(f.FilePath, freighter, StringComparison.OrdinalIgnoreCase));
            var mesh = file.Actors.First(a => a.Export.ClassName == "StaticMeshActor" && context.IsActorVisible(a)
                && file.Lighting?.IsAffectedBy(file.Package, new HashSet<int> { a.Export.UIndex }) != true);
            editor.SelectedActor = mesh;
            editor.ToggleSelectedActorVisibilityCommand.Execute(null);
            Assert.IsTrue(context.GetCategoryState(mesh.Category).IsVisible);
            Assert.IsFalse(context.IsActorVisible(mesh), "A selected mesh must still disappear when individually hidden.");
            context.GetLights(out int beforeUpdate);
            Assert.IsFalse(file.Lighting?.IsAffectedBy(file.Package, new HashSet<int> { mesh.Export.UIndex }) == true);
            file.HandleUpdate([new(PackageChange.ExportData, mesh.Export.UIndex)]);
            await (Task)LevelEditorTestHost.Invoke(editor, "ProcessPreviewUpdatesAsync");
            await (Task)LevelEditorTestHost.Invoke(editor, "ProcessPreviewUpdatesAsync");
            Assert.IsFalse(context.IsActorVisible(file.Actors.Single(a => a.Export.UIndex == mesh.Export.UIndex)));
            context.GetLights(out int afterUpdate);
            Assert.AreEqual(beforeUpdate, afterUpdate, "A mesh update must not recreate every level light.");
            context.Render();

            int actorCount = editor.Actors.Count;
            int lightingCount = StaticLightingCount(context);
            var process = Process.GetCurrentProcess();
            var memory = new List<long>();
            var heap = new List<long>();
            var objects = new List<int>();
            await PublishPendingTextureUpload(context.TextureCache);
            var previousObjects = CaptureTrackedObjects();
            for (int i = 0; i < 5; i++)
            {
                await LevelEditorTestHost.RunOperation(editor, false, _ =>
                {
                    LevelEditorTestHost.Invoke(editor, "ReloadFile", file);
                    return Task.CompletedTask;
                });
                // Reset views queue new materials. A frame requests upstream's preparation
                // batch; wait for that batch before checking settled resources.
                context.Render();
                await (Task)LevelEditorTestHost.Invoke(editor, "ProcessPreviewUpdatesAsync");
                context.Render();
                Assert.IsNull(context.ErrorText, context.ErrorText);
                ReadPixels(context, target);
                Assert.AreEqual(actorCount, editor.Actors.Count);
                Assert.AreEqual(actorCount, context.DrawList_3D.Count);
                Assert.AreEqual(lightingCount, StaticLightingCount(context));
                Assert.IsFalse(context.HasPendingGameShaderLoads);
                Assert.IsFalse(context.IsActorVisible(file.Actors.Single(a => a.Export.UIndex == mesh.Export.UIndex)));
                // Rendering can start one streaming mip upload, whose raw/sRGB views
                // vary by texture. Publish it between frames before measuring resident resources.
                await PublishPendingTextureUpload(context.TextureCache);
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                heap.Add(GC.GetTotalMemory(false));
                var currentObjects = CaptureTrackedObjects();
                WriteTrackedObjectChanges(previousObjects, currentObjects, i + 1);
                objects.Add(currentObjects.Count);
                previousObjects = currentObjects;
                process.Refresh();
                memory.Add(process.PrivateMemorySize64);
            }
            TestContext.WriteLine($"Five GPU reloads retained {actorCount} actors and {lightingCount} static-lighting registrations. After collection, private memory (MiB): {string.Join(", ", memory.Select(bytes => (bytes / 1048576d).ToString("F1")))}; live managed heap (MiB): {string.Join(", ", heap.Select(bytes => (bytes / 1048576d).ToString("F1")))}; tracked COM wrappers: {string.Join(", ", objects)}.");
            Assert.HasCount(1, objects.Skip(2).Distinct().ToList(), "Resident native wrapper count kept growing after warm-up.");
            Assert.IsFalse(file.Package.IsModified);
            LevelEditorTestHost.Invoke(editor, "CloseAllFiles");
            Assert.IsEmpty(context.DrawList_3D);
            Assert.IsEmpty(context.GetLights(out _));
            Assert.AreEqual(0, StaticLightingCount(context));
            Assert.IsFalse(context.HasPendingGameShaderLoads);

            var cancelledLoad = editor.LoadFileAsync(freighter);
            await LevelEditorTestHost.Queue(editor).StopAsync();
            await cancelledLoad;
            Assert.IsEmpty(editor.OpenFiles);
            Assert.IsEmpty(context.DrawList_3D);
            Assert.IsEmpty(context.GetLights(out _));
            Assert.AreEqual(0, StaticLightingCount(context));
            Assert.IsFalse(context.HasPendingGameShaderLoads);
        }).WaitAsync(TimeSpan.FromMinutes(4));
        }
        finally
        {
            try
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
                var remaining = CaptureTrackedObjects();
                TestContext.WriteLine($"Tracked COM wrappers after scene/context teardown: {remaining.Count}.");
                foreach (var (key, stack) in remaining) TestContext.WriteLine($"Remaining {key.Type} 0x{key.Pointer:X}: {stack}");
                Assert.IsEmpty(remaining, "Scene/context teardown must release every tracked COM wrapper.");
            }
            finally
            {
                SharpDX.Configuration.EnableObjectTracking = oldTracking;
                SharpDX.Configuration.UseThreadStaticObjectTracking = oldThreadTracking;
            }
        }
    }

    private static async Task PublishPendingTextureUpload(PreviewTextureCache cache)
    {
        var job = typeof(PreviewTextureCache).GetField("streamingJob", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(cache);
        if (job is null) return;
        await (Task)job.GetType().GetField("Task").GetValue(job);
        cache.BeginStreamingFrame();
    }

    private static Dictionary<(string Type, long Pointer, int Identity), string> CaptureTrackedObjects()
    {
        var result = new Dictionary<(string Type, long Pointer, int Identity), string>();
        foreach (var tracked in SharpDX.Diagnostics.ObjectTracker.FindActiveObjects())
            if (tracked.Object.Target is SharpDX.ComObject value)
                result[(value.GetType().FullName, value.NativePointer.ToInt64(), RuntimeHelpers.GetHashCode(value))] = tracked.StackTrace;
        return result;
    }

    private void WriteTrackedObjectChanges(Dictionary<(string Type, long Pointer, int Identity), string> before,
        Dictionary<(string Type, long Pointer, int Identity), string> after, int reload)
    {
        TestContext.WriteLine($"Reload {reload}: {after.Count} wrappers; " + string.Join(", ", after.Keys.GroupBy(key => key.Type)
            .OrderBy(group => group.Key).Select(group => $"{group.Key}={group.Count()}")));
        var added = after.Keys.Except(before.Keys).ToList();
        var removed = before.Keys.Except(after.Keys).ToList();
        foreach (string type in added.Select(key => key.Type).Concat(removed.Select(key => key.Type)).Distinct().Order())
        {
            var addedType = added.Where(key => key.Type == type).ToList();
            var removedType = removed.Where(key => key.Type == type).ToList();
            TestContext.WriteLine($"Reload {reload} {type}: +{addedType.Count}/-{removedType.Count}; added "
                + string.Join(", ", addedType.Take(3).Select(key => $"0x{key.Pointer:X}/{key.Identity}")) + "; removed "
                + string.Join(", ", removedType.Take(3).Select(key => $"0x{key.Pointer:X}/{key.Identity}")));
            if (addedType.Count > removedType.Count)
                foreach (var key in addedType)
                    TestContext.WriteLine($"Reload {reload} new {type} 0x{key.Pointer:X}/{key.Identity}: {after[key]}");
        }
    }

    private static int StaticLightingCount(MeshRenderContext context)
    {
        var registrations = typeof(MeshRenderContext).GetField("StaticLightings", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(context);
        return (int)registrations.GetType().GetProperty("Count").GetValue(registrations);
    }

    private static void EnsureDefaultTexture()
    {
        string destination = Path.Combine(AppContext.BaseDirectory, "exec", "Default.png");
        if (File.Exists(destination)) return;
        string source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../LegendaryExplorer/Resources/exec/Default.png"));
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        File.Copy(source, destination);
    }

    private static byte[] ReadPixels(MeshRenderContext context, Texture2D target)
    {
        var description = target.Description;
        description.Usage = ResourceUsage.Staging;
        description.BindFlags = BindFlags.None;
        description.CpuAccessFlags = CpuAccessFlags.Read;
        description.OptionFlags = ResourceOptionFlags.None;
        using var staging = new Texture2D(context.Device, description);
        context.ImmediateContext.CopyResource(target, staging);
        var mapped = context.ImmediateContext.MapSubresource(staging, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None);
        try
        {
            byte[] pixels = new byte[description.Width * description.Height * 4];
            for (int y = 0; y < description.Height; y++)
                Marshal.Copy(mapped.DataPointer + y * mapped.RowPitch, pixels, y * description.Width * 4, description.Width * 4);
            return pixels;
        }
        finally { context.ImmediateContext.UnmapSubresource(staging, 0); }
    }

    private static void AssertCentralGeometry(byte[] pixels, int width, int height)
    {
        var colors = new HashSet<int>();
        for (int y = height / 4; y < height * 3 / 4; y++)
            for (int x = width / 4; x < width * 3 / 4; x++)
            {
                int i = (y * width + x) * 4;
                colors.Add(pixels[i] | pixels[i + 1] << 8 | pixels[i + 2] << 16);
            }
        Assert.IsGreaterThan(20, colors.Count, "The central viewport is blank or lacks rendered geometry.");
    }
}
