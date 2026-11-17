using System;
using System.Collections.Generic;
using System.Linq;

namespace LegendaryExplorer.Tools.LevelEditor.Scene3D;

public partial class MeshRenderContext
{
    public SceneLoadResourceScope TrackSceneLoadResources() => new(this);

    public sealed class SceneLoadResourceScope : IDisposable
    {
        private MeshRenderContext context;
        private readonly HashSet<MeshStaticLighting> lighting;
        private readonly HashSet<MaterialRenderProxy> materials;
        private readonly HashSet<LightEnvironmentPrimitive> primitives = [];
        private bool committed;

        internal SceneLoadResourceScope(MeshRenderContext owner)
        {
            context = owner;
            lighting = new(owner.GetStaticLightings());
            lock (owner.PendingGameShaderLoads) materials = new(owner.PendingGameShaderLoads);
            lock (owner.LightEnvironments)
                foreach (var environment in owner.LightEnvironments.Values)
                    primitives.UnionWith(environment.GetPrimitives());
        }

        public void Commit() => committed = true;

        public void Dispose()
        {
            var owner = context;
            context = null;
            if (owner is null) return;
            try
            {
                if (committed) return;
                foreach (var item in owner.GetStaticLightings())
                    if (!lighting.Contains(item)) item.Dispose();
                lock (owner.PendingGameShaderLoads)
                    foreach (var item in owner.PendingGameShaderLoads.Where(item => !materials.Contains(item)).ToArray())
                        owner.RemovePendingGameShaderLoad(item);
                lock (owner.LightEnvironments)
                    foreach (var environment in owner.LightEnvironments.Values.ToArray())
                        foreach (var primitive in environment.GetPrimitives())
                            if (!primitives.Contains(primitive))
                                owner.RemoveLightEnvironmentPrimitive(environment, primitive);
            }
            finally
            {
                lighting.Clear();
                materials.Clear();
                primitives.Clear();
            }
        }
    }
}
