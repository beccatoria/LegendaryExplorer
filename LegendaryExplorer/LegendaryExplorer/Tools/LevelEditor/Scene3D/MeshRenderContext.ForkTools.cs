using System;
using System.Windows.Input;

namespace LegendaryExplorer.Tools.LevelEditor.Scene3D;

public partial class MeshRenderContext
{
    public bool ShowDebugStatsOverlay { get; set; } = App.IsDebug;
    public bool TintVolumetricPreview { get; set; }
    public bool OutlineSelectedVolumetrics { get; set; } = true;
    public bool TurboCameraMovementEnabled { get; set; }
    public float TurboCameraMovementMultiplier { get; set; } = 10f;

    public static float CalculateCameraMovementSpeedMultiplier(ModifierKeys modifiers, bool turboEnabled, float turboMultiplier)
    {
        float multiplier = modifiers.HasFlag(ModifierKeys.Shift) ? FastCameraMultiplier
            : modifiers.HasFlag(ModifierKeys.Control) ? 0.25f : 1f;
        if (!turboEnabled) return multiplier;
        return multiplier * (float.IsFinite(turboMultiplier) && turboMultiplier > 0 ? turboMultiplier : 10f);
    }

    public void RenderMeshAsWireframe(Mesh<LEVertex> mesh)
    {
        bool saved = Wireframe;
        Wireframe = true;
        try
        {
            DefaultEffect.PrepDraw(ImmediateContext, AlphaBlendState, GetWorldConstants(mesh.LocalToWorld));
            ImmediateContext.InputAssembler.InputLayout = LEVertexDefaultInputLayout;
            ImmediateContext.VertexShader.Set(LEVertexDefaultVertexShader);
            DefaultEffect.RenderObject(ImmediateContext, mesh, 0, mesh.Triangles.Count * 3, null);
        }
        finally
        {
            Wireframe = saved;
        }
    }

    public void RenderVolumetricTint(Mesh<LEVertex> mesh)
    {
        ShaderFlags saved = RenderFlags;
        try
        {
            RenderFlags |= ShaderFlags.VolumetricTint;
            SetMeshRasterizerState(false, mesh.LocalToWorld.GetDeterminant() < 0);
            ImmediateContext.OutputMerger.SetDepthStencilState(TranslucentDepthState);
            DefaultEffect.PrepDraw(ImmediateContext, AlphaBlendState, GetWorldConstants(mesh.LocalToWorld));
            ImmediateContext.InputAssembler.InputLayout = LEVertexDefaultInputLayout;
            ImmediateContext.VertexShader.Set(LEVertexDefaultVertexShader);
            DefaultEffect.RenderObject(ImmediateContext, mesh, 0, mesh.Triangles.Count * 3, null);
        }
        finally
        {
            RenderFlags = saved;
            ImmediateContext.OutputMerger.SetDepthStencilState(DefaultDepthState);
            RestoreRasterizerState();
        }
    }
}
