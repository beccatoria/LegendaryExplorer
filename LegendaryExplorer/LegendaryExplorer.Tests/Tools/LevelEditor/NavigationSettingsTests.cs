using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json;
using System.Numerics;
using System.Windows.Input;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class NavigationSettingsTests
{
    [TestMethod]
    public void MovementModifiers_PreserveShiftPriority()
    {
        Assert.AreEqual(1f, Multiplier(ModifierKeys.None));
        Assert.AreEqual(0.25f, Multiplier(ModifierKeys.Control));
        Assert.AreEqual(10f, Multiplier(ModifierKeys.Shift));
        Assert.AreEqual(10f, Multiplier(ModifierKeys.Control | ModifierKeys.Shift));
    }

    private static float Multiplier(ModifierKeys modifiers)
        => MeshRenderContext.CalculateCameraMovementSpeedMultiplier(modifiers);

    [TestMethod]
    public void LegacyViewState_RetainsOriginalLightingAndNavigationDefaults()
    {
        var state = JsonConvert.DeserializeObject<RecentViewState>("{\"CameraX\":12,\"IsOrthographicView\":true,\"CameraOrthoWidth\":0}");
        Assert.IsTrue(state.UseGameShaders);
        Assert.IsTrue(state.UseDynamicLighting);
        Assert.IsTrue(state.UseLightMaps);
        Assert.IsTrue(state.UseLocalCoordsForWidget);
        Assert.AreEqual(ViewportLightingMode.Level, state.LightingMode);
        Assert.IsNull(state.PerspectiveCamera);
        var camera = new SceneCamera();
        state.RestoreCamera(camera);
        Assert.AreEqual(5000f, camera.OrthoWidth);
        camera.RestorePerspectiveState();
        Assert.AreEqual(new Vector3(12, 0, 0), camera.Position);
    }

    [TestMethod]
    public void LegacyViewState_MissingVisibilityFieldsKeepOriginalDefaults()
    {
        var state = JsonConvert.DeserializeObject<RecentViewState>("{\"CameraX\":12}");

        Assert.AreEqual(ObjectRenderMode.Full, state.ObjectRenderMode);
        Assert.IsTrue(state.OutlineSelectedVolumetrics);
        Assert.IsFalse(state.TintVolumetricPreview);
        Assert.IsTrue(state.ShowStageNodes);
        Assert.IsTrue(state.ShowStageCameras);
    }

    [TestMethod]
    public void ViewState_CategoryVisibilityAndDistanceSurviveRoundTrip()
    {
        var state = new RecentViewState { RenderDistance = 12000,
            CategoryVisibility = new() { ["Cameras"] = false, ["Cinematics"] = true },
            TintVolumetricPreview = true, ShowStageNodes = false };
        var loaded = JsonConvert.DeserializeObject<RecentViewState>(JsonConvert.SerializeObject(state));
        Assert.AreEqual(12000, loaded.RenderDistance);
        Assert.IsFalse(loaded.CategoryVisibility["Cameras"]);
        Assert.IsTrue(loaded.CategoryVisibility["Cinematics"]);
        Assert.IsTrue(loaded.TintVolumetricPreview);
        Assert.IsFalse(loaded.ShowStageNodes);
    }

    [TestMethod]
    public void TopDownState_RoundTripsPerspectiveCameraAndNewSettings()
    {
        var camera = new SceneCamera { Position = new Vector3(10, 20, 30), Pitch = 0.4f, Yaw = 1.2f, FocusDepth = 600 };
        var perspective = camera.CaptureView();
        camera.SavePerspectiveState();
        camera.IsOrthographic = true;
        camera.Position = new Vector3(90, 80, 40000);
        camera.OrthoWidth = 2400;
        var state = new RecentViewState { UseGameShaders = false, UseDynamicLighting = false, UseLightMaps = false,
            UseLocalCoordsForWidget = false, LightingMode = ViewportLightingMode.Unlit, RenderDistance = 15000 };
        state.CaptureCamera(camera);
        var loaded = JsonConvert.DeserializeObject<RecentViewState>(JsonConvert.SerializeObject(state));
        var restored = new SceneCamera();
        loaded.RestoreCamera(restored);
        Assert.IsTrue(restored.IsOrthographic);
        Assert.AreEqual(camera.CaptureView(), restored.CaptureView());
        Assert.AreEqual(2400f, restored.OrthoWidth);
        Assert.AreEqual(perspective, restored.SavedPerspectiveView.Value);
        restored.IsOrthographic = false;
        restored.RestorePerspectiveState();
        Assert.AreEqual(perspective, restored.CaptureView());
        Assert.IsFalse(loaded.UseGameShaders);
        Assert.IsFalse(loaded.UseDynamicLighting);
        Assert.IsFalse(loaded.UseLightMaps);
        Assert.IsFalse(loaded.UseLocalCoordsForWidget);
        Assert.AreEqual(ViewportLightingMode.Unlit, loaded.LightingMode);
    }

    [TestMethod]
    public void PerspectiveState_RoundTripsCameraFocusWithoutChangingMode()
    {
        var camera = new SceneCamera { Position = new Vector3(11, 22, 33), Pitch = 0.3f, Yaw = 0.6f, FocusDepth = 450 };
        var state = new RecentViewState();
        state.CaptureCamera(camera);
        var restored = new SceneCamera();
        state.RestoreCamera(restored);
        Assert.IsFalse(restored.IsOrthographic);
        Assert.AreEqual(camera.CaptureView(), restored.CaptureView());
    }
}
