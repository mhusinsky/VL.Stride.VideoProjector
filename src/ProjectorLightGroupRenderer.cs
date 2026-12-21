using System;
using System.Collections.Generic;
using System.Linq;
using Stride.Core.Collections;
using Stride.Core.Mathematics;
using Stride.Graphics;
using Stride.Rendering;
using Stride.Rendering.Lights;
using Stride.Rendering.Shadows;
using Stride.Shaders;

namespace VL.Stride.VideoProjector.Rendering
{
    /// <summary>
    /// Light renderer for <see cref="LightVideoProjector"/>. Plays the role LightSpotGroupRenderer plays for LightSpot.
    /// Lights are grouped by shadow renderer/type, texture, sampler and flip mode (those change the shader or its resources).
    /// Everything else (matrices, UVs, mask, falloff) is per light.
    /// </summary>
    internal sealed class ProjectorLightGroupRenderer : LightGroupRendererDynamic
    {
        private const int UnusedGroupLifetime = 120; // frames

        private readonly Dictionary<GroupKey, PooledGroup> groupPool = new();
        private readonly List<LightShaderGroupEntry<GroupKey>> activeGroups = new();
        private readonly Dictionary<GroupKey, List<LightDynamicEntry>> lightsPerGroup = new();
        private readonly List<GroupKey> groupOrder = new();
        private readonly List<GroupKey> keysToRemove = new();
        private SamplerState defaultSampler;
        private long frame;
        private int traceCount;

        public override Type[] LightTypes { get; } = { typeof(LightVideoProjector) };

        public override void Initialize(RenderContext context)
        {
            base.Initialize(context);

            // Black border outside the image: a projector doesn't repeat its edge pixels.
            var description = new SamplerStateDescription(TextureFilter.Linear, TextureAddressMode.Border)
            {
                BorderColor = new Color4(0, 0, 0, 0),
            };
            defaultSampler = SamplerState.New(context.GraphicsDevice, description);
        }

        public override void Unload()
        {
            groupPool.Clear();
            activeGroups.Clear();
            defaultSampler?.Dispose();
            defaultSampler = null;
            base.Unload();
        }

        public override LightShaderGroupDynamic CreateLightShaderGroup(RenderDrawContext context, ILightShadowMapShaderGroupData shadowShaderGroupData)
        {
            // Used by effects that render a single light group (e.g. light shafts).
            return new ProjectorLightShaderGroup(context.RenderContext, shadowShaderGroupData, null, defaultSampler, ProjectorFlipMode.None);
        }

        public override void Reset()
        {
            base.Reset();

            activeGroups.Clear();
            frame++;

            // Drop groups that haven't been used for a while (e.g. a texture that was replaced)
            keysToRemove.Clear();
            foreach (var pair in groupPool)
            {
                if (frame - pair.Value.LastUsedFrame > UnusedGroupLifetime)
                    keysToRemove.Add(pair.Key);
                else
                    pair.Value.Group.Reset();
            }
            foreach (var key in keysToRemove)
                groupPool.Remove(key);
        }

        public override void SetViews(List<RenderView> views)
        {
            base.SetViews(views);

            foreach (var pair in groupPool)
                pair.Value.Group.SetViews(views);
        }

        public override void ProcessLights(ProcessLightsParameters parameters)
        {
            if (parameters.LightIndices.Count == 0)
                return;

            foreach (var list in lightsPerGroup.Values)
                list.Clear();
            groupOrder.Clear();

            // Sort the lights into groups. Each group must get all of its lights for a view in one AddView call.
            foreach (var lightIndex in parameters.LightIndices)
            {
                var light = parameters.LightCollection[lightIndex];
                if (light.Type is not LightVideoProjector projector)
                    continue;

                LightShadowMapTexture shadowTexture = null;
                ILightShadowMapRenderer shadowRenderer = null;
                LightShadowType shadowType = 0;

                if (parameters.ShadowMapRenderer != null
                    && parameters.ShadowMapTexturesPerLight.TryGetValue(light, out shadowTexture)
                    && shadowTexture.Atlas != null) // atlas could not be allocated? treat it as a non-shadowed light
                {
                    shadowType = shadowTexture.ShadowType;
                    shadowRenderer = shadowTexture.Renderer;
                }
                else
                {
                    shadowTexture = null;
                }

                var key = new GroupKey(shadowRenderer, shadowType, projector.ProjectiveTexture, projector.Sampler ?? defaultSampler, projector.FlipMode);

                if (!lightsPerGroup.TryGetValue(key, out var lights))
                    lightsPerGroup.Add(key, lights = new List<LightDynamicEntry>());
                if (lights.Count == 0)
                    groupOrder.Add(key);
                lights.Add(new LightDynamicEntry(light, shadowTexture));
            }

            // We handle every light of our type, nothing is left for other renderers.
            parameters.LightIndices.Clear();

            if (VideoProjectorModule.IsTracing && traceCount < 20)
            {
                traceCount++;
                VideoProjectorModule.Trace($"ProcessLights: view {parameters.ViewIndex}, {groupOrder.Count} group(s), shadow map renderer {(parameters.ShadowMapRenderer != null ? "yes" : "no")}.");
            }

            foreach (var key in groupOrder)
            {
                var lights = lightsPerGroup[key];
                var group = FindOrCreateGroup(key, parameters);

                var allowedLightCount = group.AddView(parameters.ViewIndex, parameters.View, lights.Count);
                for (int i = 0; i < allowedLightCount; i++)
                    group.AddLight(lights[i].Light, lights[i].ShadowMapTexture);

                var entry = new LightShaderGroupEntry<GroupKey>(key, group);
                if (!activeGroups.Contains(entry))
                    activeGroups.Add(entry);
            }

            // Don't keep references to lights or textures until the next frame
            foreach (var key in groupOrder)
                lightsPerGroup[key].Clear();

            // Forget empty lists of textures that are gone
            if (lightsPerGroup.Count > 64)
                lightsPerGroup.Clear();
        }

        private ProjectorLightShaderGroup FindOrCreateGroup(GroupKey key, ProcessLightsParameters parameters)
        {
            if (!groupPool.TryGetValue(key, out var pooled))
            {
                var shadowGroupData = key.ShadowRenderer?.CreateShaderGroupData(key.ShadowType);
                var group = new ProjectorLightShaderGroup(parameters.Context.RenderContext, shadowGroupData, key.Texture, key.Sampler, key.FlipMode);
                group.SetViews(parameters.Views);
                pooled = new PooledGroup { Group = group };
                groupPool.Add(key, pooled);
            }

            pooled.LastUsedFrame = frame;
            return pooled.Group;
        }

        public override void UpdateShaderPermutationEntry(ForwardLightingRenderFeature.LightShaderPermutationEntry shaderEntry)
        {
            // Stable order, so the same lights always give the same shader permutation
            foreach (var entry in activeGroups
                .OrderBy(e => e.Key.ShadowRenderer != null)
                .ThenBy(e => e.Key.Texture != null)
                .ThenBy(e => (int)e.Key.ShadowType)
                .ThenBy(e => (int)e.Key.FlipMode))
            {
                shaderEntry.DirectLightGroups.Add(entry.Value);
            }
        }

        private sealed class PooledGroup
        {
            public ProjectorLightShaderGroup Group;
            public long LastUsedFrame;
        }

        internal readonly record struct GroupKey(
            ILightShadowMapRenderer ShadowRenderer,
            LightShadowType ShadowType,
            Texture Texture,
            SamplerState Sampler,
            ProjectorFlipMode FlipMode);

        /// <summary>
        /// One group of projector lights = one ProjectorLightGroup shader in the lighting composition.
        /// </summary>
        private sealed class ProjectorLightShaderGroup : LightShaderGroupDynamic
        {
            private readonly Texture texture;
            private readonly SamplerState sampler;
            private readonly ProjectorFlipMode flipMode;
            private readonly object applyLock = new();
            private int drawTraceCount;

            private Vector4[] positions = Array.Empty<Vector4>();
            private Vector4[] directions = Array.Empty<Vector4>();
            private Vector4[] colors = Array.Empty<Vector4>();
            private Matrix[] worldToProjectorUV = Array.Empty<Matrix>();
            private Vector4[] uvScaleOffsets = Array.Empty<Vector4>();
            private Vector4[] projectionParams = Array.Empty<Vector4>();

            private ValueParameterKey<int> countKey;
            private ValueParameterKey<Vector4> positionsKey;
            private ValueParameterKey<Vector4> directionsKey;
            private ValueParameterKey<Vector4> colorsKey;
            private ValueParameterKey<Matrix> worldToProjectorUVKey;
            private ValueParameterKey<Vector4> uvScaleOffsetKey;
            private ValueParameterKey<Vector4> projectionParamsKey;
            private ObjectParameterKey<Texture> textureKey;
            private ObjectParameterKey<SamplerState> samplerKey;

            public ProjectorLightShaderGroup(RenderContext renderContext, ILightShadowMapShaderGroupData shadowGroupData, Texture texture, SamplerState sampler, ProjectorFlipMode flipMode)
                : base(renderContext, shadowGroupData)
            {
                this.texture = texture;
                this.sampler = sampler;
                this.flipMode = flipMode;
            }

            public override void UpdateLayout(string compositionName)
            {
                base.UpdateLayout(compositionName);

                countKey = DirectLightGroupPerDrawKeys.LightCount.ComposeWith(compositionName);
                positionsKey = ProjectorLightGroupKeys.LightPositions.ComposeWith(compositionName);
                directionsKey = ProjectorLightGroupKeys.LightDirections.ComposeWith(compositionName);
                colorsKey = ProjectorLightGroupKeys.LightColors.ComposeWith(compositionName);
                worldToProjectorUVKey = ProjectorLightGroupKeys.WorldToProjectorUV.ComposeWith(compositionName);
                uvScaleOffsetKey = ProjectorLightGroupKeys.UVScaleOffset.ComposeWith(compositionName);
                projectionParamsKey = ProjectorLightGroupKeys.ProjectionParams.ComposeWith(compositionName);
                textureKey = ProjectorLightGroupKeys.ProjectionTexture.ComposeWith(compositionName);
                samplerKey = ProjectorLightGroupKeys.ProjectionSampler.ComposeWith(compositionName);
            }

            protected override void UpdateLightCount()
            {
                base.UpdateLightCount();

                var count = LightCurrentCount;
                var mixin = new ShaderMixinSource();
                mixin.Mixins.Add(new ShaderClassSource(ProjectorLightGroupKeys.ShaderName, count, texture != null, (int)flipMode));
                ShadowGroup?.ApplyShader(mixin);
                ShaderSource = mixin;
                VideoProjectorModule.Trace($"Light group shader: {mixin}");

                Array.Resize(ref positions, count);
                Array.Resize(ref directions, count);
                Array.Resize(ref colors, count);
                Array.Resize(ref worldToProjectorUV, count);
                Array.Resize(ref uvScaleOffsets, count);
                Array.Resize(ref projectionParams, count);
            }

            public override int AddView(int viewIndex, RenderView renderView, int lightCount)
            {
                base.AddView(viewIndex, renderView, lightCount);

                // Like the spot light renderer: allow more lights than LightCurrentCount, they get culled per draw
                return lightCount;
            }

            public override void ApplyDrawParameters(RenderDrawContext context, int viewIndex, ParameterCollection parameters, ref BoundingBoxExt boundingBox)
            {
                lock (applyLock)
                {
                    currentLights.Clear();
                    var lightRange = lightRanges[viewIndex];
                    for (int i = lightRange.Start; i < lightRange.End; ++i)
                        currentLights.Add(lights[i]);

                    // Shadows: the shadow group data iterates currentLights with the same culling, so indices match.
                    base.ApplyDrawParameters(context, viewIndex, parameters, ref boundingBox);

                    var maxMipLevel = texture != null ? Texture.CountMips(texture.Width, texture.Height) - 1 : 0;

                    var box = (BoundingBox)boundingBox;
                    var count = 0;
                    for (int i = 0; i < currentLights.Count && count < LightCurrentCount; i++)
                    {
                        var light = currentLights[i].Light;
                        if (!light.BoundingBox.Intersects(ref box))
                            continue;

                        var projector = (LightVideoProjector)light.Type;

                        var referenceDistance = MathF.Max(projector.ReferenceDistance, 0.0001f);
                        positions[count] = new Vector4(light.Position, projector.InvSquareRange);
                        directions[count] = new Vector4(light.Direction, referenceDistance * referenceDistance);
                        colors[count] = new Vector4(light.Color.R, light.Color.G, light.Color.B, (float)projector.Attenuation);
                        worldToProjectorUV[count] = projector.WorldToProjector;
                        uvScaleOffsets[count] = new Vector4(projector.UVScale, projector.UVOffset.X, projector.UVOffset.Y);
                        projectionParams[count] = new Vector4(
                            maxMipLevel * Math.Clamp(projector.MipMapScale, 0f, 1f),
                            MathF.Max(projector.TransitionArea, 0f),
                            (float)projector.ClipMode,
                            0f);
                        count++;
                    }

                    if (VideoProjectorModule.IsTracing && drawTraceCount < 5)
                    {
                        drawTraceCount++;
                        VideoProjectorModule.Trace($"ApplyDrawParameters: {count} of {currentLights.Count} light(s) touch the drawn object, texture {(texture != null ? "yes" : "no")}.");
                    }

                    parameters.Set(countKey, count);
                    parameters.Set(positionsKey, positions);
                    parameters.Set(directionsKey, directions);
                    parameters.Set(colorsKey, colors);
                    parameters.Set(worldToProjectorUVKey, worldToProjectorUV);
                    parameters.Set(uvScaleOffsetKey, uvScaleOffsets);
                    parameters.Set(projectionParamsKey, projectionParams);
                    parameters.Set(textureKey, texture);
                    parameters.Set(samplerKey, sampler);
                }
            }
        }
    }
}
