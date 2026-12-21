using System.Linq;
using Stride.Core;
using Stride.Engine;
using Stride.Engine.Design;
using Stride.Games;
using Stride.Rendering;
using Stride.Rendering.Lights;
using Stride.Rendering.Shadows;
using VL.Stride.VideoProjector.Rendering;

namespace VL.Stride.VideoProjector
{
    /// <summary>
    /// Registers the renderers for projector lights in every graphics compositor that renders this entity's scene.
    /// Add it once, e.g. to the projector's entity. Without it, LightVideoProjector lights stay dark.
    /// Stride and VL.Stride stay unchanged: the renderers are added at runtime to ForwardLightingRenderFeature.LightRenderers
    /// and ShadowMapRenderer.Renderers.
    /// </summary>
    [DataContract("VL.Stride.VideoProjector.ProjectorLightRenderers")]
    [Display("Projector Light Renderers")]
    [DefaultEntityComponentRenderer(typeof(ProjectorLightRenderersProcessor))]
    public sealed class ProjectorLightRenderers : EntityComponent
    {
        static ProjectorLightRenderers()
        {
            // Must happen before the component reaches a scene, so Stride can find the processor type.
            VideoProjectorModule.EnsureRegistered();
        }

        public ProjectorLightRenderers()
        {
            VideoProjectorModule.Trace("ProjectorLightRenderers component created.");
            if (VideoProjectorModule.IsTracing)
                lock (TracedInstances) TracedInstances.Add(new System.WeakReference<ProjectorLightRenderers>(this));
        }

        internal static readonly System.Collections.Generic.List<System.WeakReference<ProjectorLightRenderers>> TracedInstances = new();

        /// <summary>Diagnostics only: describes the scene this component lives in.</summary>
        internal static void TraceSceneState()
        {
            lock (TracedInstances)
            {
                foreach (var weak in TracedInstances)
                {
                    if (!weak.TryGetTarget(out var component))
                        continue;
                    var entity = component.Entity;
                    var manager = entity?.EntityManager;
                    var sceneInstance = manager as SceneInstance;
                    var hasType = manager?.ComponentTypes.Any(t => t.AsType() == typeof(ProjectorLightRenderers)) ?? false;
                    var processors = manager?.Processors.Select(p => p.GetType().Name).Distinct().ToArray() ?? System.Array.Empty<string>();
                    VideoProjectorModule.Trace($"Scene state: entity {(entity != null ? entity.Name : "none")}, manager {manager?.GetType().Name ?? "none"}, " +
                        $"type known {hasType}, visibility groups {sceneInstance?.VisibilityGroups.Count ?? -1}, processors [{string.Join(", ", processors)}]");
                }
            }
        }
    }

    /// <summary>
    /// Stride creates one instance per visibility group, i.e. per render system (graphics compositor) that draws the scene.
    /// Each instance makes sure its render system has the projector renderers. It checks every frame, because VL can
    /// refill the renderer lists when the compositor is patched.
    /// </summary>
    internal sealed class ProjectorLightRenderersProcessor : EntityProcessor<ProjectorLightRenderers>, IEntityComponentRenderProcessor
    {
        public VisibilityGroup VisibilityGroup { get; set; }

        public ProjectorLightRenderersProcessor()
        {
            VideoProjectorModule.Trace("Render processor created.");
        }

        public override void Update(GameTime time)
        {
            EnsureRenderers();
        }

        public override void Draw(RenderContext context)
        {
            EnsureRenderers();
        }

        private void EnsureRenderers()
        {
            if (ComponentDatas.Count == 0)
                return;

            var renderSystem = VisibilityGroup?.RenderSystem;
            if (renderSystem is null)
                return;

            var found = false;
            foreach (var rootFeature in renderSystem.RenderFeatures)
            {
                if (rootFeature is not MeshRenderFeature meshRenderFeature)
                    continue;

                foreach (var subFeature in meshRenderFeature.RenderFeatures)
                {
                    if (subFeature is ForwardLightingRenderFeature forwardLighting)
                    {
                        EnsureRenderers(forwardLighting);
                        found = true;
                    }
                }
            }

            if (!found && !warnedNoForwardLighting)
            {
                warnedNoForwardLighting = true;
                VideoProjectorModule.Log.Warning("No ForwardLightingRenderFeature found in a graphics compositor: projector lights can't be rendered there.");
                VideoProjectorModule.Trace("No ForwardLightingRenderFeature found.");
            }
        }

        private bool warnedNoForwardLighting;

        // A renderer of the same name but from another assembly comes from before a hot reload of this project.
        private static bool IsStale(object renderer, System.Type currentType)
            => renderer.GetType() != currentType && renderer.GetType().FullName == currentType.FullName;

        private static void EnsureRenderers(ForwardLightingRenderFeature forwardLighting)
        {
            var lightRenderers = forwardLighting.LightRenderers;

            for (int i = lightRenderers.Count - 1; i >= 0; i--)
            {
                if (IsStale(lightRenderers[i], typeof(ProjectorLightGroupRenderer)))
                {
                    lightRenderers.RemoveAt(i); // unloads it
                    VideoProjectorModule.Trace("Removed light renderer of a previous build.");
                }
            }

            if (forwardLighting.ShadowMapRenderer is ShadowMapRenderer staleCheck)
                staleCheck.Renderers.RemoveAll(r => IsStale(r, typeof(ProjectorShadowMapRenderer)));

            if (!lightRenderers.Any(r => r is ProjectorLightGroupRenderer))
            {
                lightRenderers.Add(new ProjectorLightGroupRenderer());
                VideoProjectorModule.Log.Info("Projector light renderer added to the forward lighting of a graphics compositor.");
                VideoProjectorModule.Trace("Light renderer added to ForwardLightingRenderFeature.");
            }

            if (forwardLighting.ShadowMapRenderer is ShadowMapRenderer shadowMapRenderer
                && !shadowMapRenderer.Renderers.Any(r => r is ProjectorShadowMapRenderer))
            {
                // Render shadow casters in the same stage as the spot light shadows
                var casterStage = shadowMapRenderer.Renderers.OfType<LightSpotShadowMapRenderer>().FirstOrDefault()?.ShadowCasterRenderStage
                    ?? shadowMapRenderer.Renderers.OfType<LightShadowMapRendererBase>().FirstOrDefault()?.ShadowCasterRenderStage;

                if (casterStage != null)
                {
                    shadowMapRenderer.Renderers.Add(new ProjectorShadowMapRenderer { ShadowCasterRenderStage = casterStage });
                    VideoProjectorModule.Log.Info("Projector shadow map renderer added.");
                    VideoProjectorModule.Trace("Shadow map renderer added.");
                }
            }
        }
    }
}
