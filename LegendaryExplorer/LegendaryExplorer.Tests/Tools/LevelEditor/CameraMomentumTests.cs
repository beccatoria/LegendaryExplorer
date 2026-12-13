using LegendaryExplorer.Tools.LevelEditor;
using LegendaryExplorer.Tools.LevelEditor.Scene3D;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Numerics;
using System.Windows.Input;

namespace LegendaryExplorer.Tests.Tools.LevelEditor;

[TestClass]
public class CameraMomentumTests
{
    [TestMethod]
    public void AccelerationAndCoasting_AgreeAtDifferentFrameRates()
    {
        static Vector3 Move(int framesPerSecond)
        {
            var context = CreateContext();
            using var cache = context.PackageCache;
            context.KeyDown(Key.W);
            for (int frame = 0; frame < framesPerSecond; frame++) context.UpdateCameraMovement(1f / framesPerSecond, ModifierKeys.None);
            context.KeyUp(Key.W);
            for (int frame = 0; frame < framesPerSecond / 2; frame++) context.UpdateCameraMovement(1f / framesPerSecond, ModifierKeys.None);
            return context.Camera.Position;
        }

        Assert.IsTrue(Vector3.Distance(Move(30), Move(120)) < 0.01f, "Easing should cover the same distance at 30 and 120 frames per second.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FocusLoss_StopsCoastingAfterTheMovementKeyIsReleased(bool mouseFocus)
    {
        var context = CreateContext();
        using var cache = context.PackageCache;
        context.KeyDown(Key.W);
        context.UpdateCameraMovement(0.1f, ModifierKeys.None);
        var accelerated = context.Camera.Position;
        Assert.IsTrue(accelerated.Length() > 0 && accelerated.Length() < context.CameraSpeed * 0.1f);
        context.KeyUp(Key.W);
        context.UpdateCameraMovement(0.1f, ModifierKeys.None);
        Assert.IsTrue(context.Camera.Position.Length() > accelerated.Length(), "Key release should ease out rather than stop immediately.");
        if (mouseFocus) Assert.IsTrue(context.LostMouseFocus());
        else Assert.IsTrue(context.LostKeyboardFocus());
        var stopped = context.Camera.Position;
        context.UpdateCameraMovement(1f, ModifierKeys.None);
        Assert.AreEqual(stopped, context.Camera.Position);
    }

    [TestMethod]
    public void RestoredCameraAndProjectionChanges_DoNotResumeOldMomentum()
    {
        var context = CreateContext();
        using var cache = context.PackageCache;
        context.KeyDown(Key.W);
        context.UpdateCameraMovement(0.2f, ModifierKeys.None);
        context.KeyUp(Key.W);
        context.Camera.Position = new Vector3(100, 200, 300);
        context.ResetCameraMomentum();
        context.UpdateCameraMovement(0.1f, ModifierKeys.None);
        Assert.AreEqual(new Vector3(100, 200, 300), context.Camera.Position);

        context.KeyDown(Key.W);
        context.UpdateCameraMovement(0.2f, ModifierKeys.None);
        context.KeyUp(Key.W);
        var stopped = context.Camera.Position;
        context.Camera.IsOrthographic = true;
        context.UpdateCameraMovement(0.1f, ModifierKeys.None);
        context.Camera.IsOrthographic = false;
        context.UpdateCameraMovement(0.1f, ModifierKeys.None);
        Assert.AreEqual(stopped, context.Camera.Position);
    }

    [TestMethod]
    public void MomentumTarget_RetainsControlSlowAndShiftFast()
    {
        static float Distance(ModifierKeys modifiers)
        {
            var context = CreateContext();
            using var cache = context.PackageCache;
            context.KeyDown(Key.W);
            context.UpdateCameraMovement(1f, modifiers);
            return context.Camera.Position.Length();
        }

        float normal = Distance(ModifierKeys.None);
        Assert.AreEqual(normal * 0.25f, Distance(ModifierKeys.Control), 0.001f);
        Assert.AreEqual(normal * 10, Distance(ModifierKeys.Shift), 0.01f);
        Assert.AreEqual(normal * 10, Distance(ModifierKeys.Control | ModifierKeys.Shift), 0.1f);
    }

    [TestMethod]
    [DataRow(ModifierKeys.Control, 25f)]
    [DataRow(ModifierKeys.Shift, 1000f)]
    [DataRow(ModifierKeys.Control | ModifierKeys.Shift, 1000f)]
    public void ScrollMovement_UsesTheSameSpeedModifiers(ModifierKeys modifiers, float distance)
    {
        var context = CreateContext();
        using var cache = context.PackageCache;
        context.MouseScroll(120, modifiers);
        Assert.AreEqual(distance, context.Camera.Position.Length(), 0.001f);
    }

    [TestMethod]
    public void ControllerFlight_CoastsOnReleaseAndStopsOnDisconnect()
    {
        var context = new ControllerContext { Input = new GamepadInput(Vector2.UnitY, Vector2.Zero, 0) };
        using var cache = context.PackageCache;
        context.Camera.FirstPerson = true;
        context.UpdateCameraMovement(.2f, ModifierKeys.None);
        var moving = context.Camera.Position;
        context.Input = new GamepadInput(Vector2.Zero, Vector2.Zero, 0);
        context.UpdateCameraMovement(.1f, ModifierKeys.None);
        Assert.IsGreaterThan(0f, Vector3.Distance(moving, context.Camera.Position));
        context.Input = null;
        var disconnected = context.Camera.Position;
        context.UpdateCameraMovement(.1f, ModifierKeys.None);
        Assert.AreEqual(disconnected, context.Camera.Position);
    }

    private sealed class ControllerContext() : MeshRenderContext(sharePackages: false)
    {
        internal GamepadInput? Input;
        internal override GamepadInput? GetCameraGamepadInput(float timestep) => Input;
    }

    private static MeshRenderContext CreateContext()
    {
        var context = new MeshRenderContext(sharePackages: false);
        context.Camera.FirstPerson = true;
        return context;
    }
}
