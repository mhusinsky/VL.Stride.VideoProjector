using System;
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
    /// Shadow maps for <see cref="LightVideoProjector"/>. Same as Stride's LightSpotShadowMapRenderer, but the shadow camera
    /// uses the projector's (off-center) view and projection. The receiver shader is Stride's ShadowMapReceiverSpot, unchanged.
    /// </summary>
    internal sealed class ProjectorShadowMapRenderer : LightShadowMapRendererBase
    {
        private PoolListStruct<ProjectorShadowMapShaderData> shaderDataPool;

        public ProjectorShadowMapRenderer()
        {
            shaderDataPool = new PoolListStruct<ProjectorShadowMapShaderData>(8, () => new ProjectorShadowMapShaderData());
        }

        public override void Reset(RenderContext context)
        {
            base.Reset(context);
            shaderDataPool.Clear();
        }

        public override ILightShadowMapShaderGroupData CreateShaderGroupData(LightShadowType shadowType)
        {
            return new ProjectorShadowMapGroupShaderData(shadowType);
        }

        public override bool CanRenderLight(IDirectLight light)
        {
            return light is LightVideoProjector;
        }

        public override void Collect(RenderContext context, RenderView sourceView, LightShadowMapTexture lightShadowMap)
        {
            var shadow = (LightStandardShadowMap)lightShadowMap.Shadow;
            var renderLight = lightShadowMap.RenderLight;
            var projector = (LightVideoProjector)renderLight.Type;

            var shaderData = shaderDataPool.Add();
            lightShadowMap.ShaderData = shaderData;
            shaderData.Texture = lightShadowMap.Atlas.Texture;
            shaderData.DepthBias = shadow.BiasParameters.DepthBias;
            shaderData.OffsetScale = shadow.BiasParameters.NormalOffsetScale;

            var nearClip = projector.ComputedNear;
            var farClip = projector.ComputedFar;
            shaderData.DepthRange = new Vector2(nearClip, farClip);

            // The shadow camera is the projector itself
            var viewMatrix = projector.View;
            var projectionMatrix = projector.RenderProjection;
            var viewProjectionMatrix = projector.ViewProjection;

            var shadowMapRectangle = lightShadowMap.GetRectangle(0);

            var cascadeTextureCoords = new Vector4(
                (float)shadowMapRectangle.Left / lightShadowMap.Atlas.Width,
                (float)shadowMapRectangle.Top / lightShadowMap.Atlas.Height,
                (float)shadowMapRectangle.Right / lightShadowMap.Atlas.Width,
                (float)shadowMapRectangle.Bottom / lightShadowMap.Atlas.Height);

            float leftX = (float)lightShadowMap.Size / lightShadowMap.Atlas.Width * 0.5f;
            float leftY = (float)lightShadowMap.Size / lightShadowMap.Atlas.Height * 0.5f;
            float centerX = 0.5f * (cascadeTextureCoords.X + cascadeTextureCoords.Z);
            float centerY = 0.5f * (cascadeTextureCoords.Y + cascadeTextureCoords.W);

            // World space -> atlas UV
            Matrix.Scaling(leftX, -leftY, 1.0f, out var scaleMatrix);
            Matrix.Translation(centerX, centerY, 0.0f, out var translationMatrix);
            Matrix.Multiply(ref scaleMatrix, ref translationMatrix, out var adjustmentMatrix);
            Matrix.Multiply(ref viewProjectionMatrix, ref adjustmentMatrix, out shaderData.WorldToShadowCascadeUV);

            shaderData.ViewMatrix = viewMatrix;
            shaderData.ProjectionMatrix = projectionMatrix;

            var shadowRenderView = CreateRenderView();
            shadowRenderView.RenderView = sourceView;
            shadowRenderView.ShadowMapTexture = lightShadowMap;
            shadowRenderView.Rectangle = shadowMapRectangle;
            shadowRenderView.View = viewMatrix;
            shadowRenderView.Projection = projectionMatrix;
            shadowRenderView.ViewProjection = viewProjectionMatrix;
            shadowRenderView.ViewSize = new Vector2(shadowMapRectangle.Width, shadowMapRectangle.Height);
            shadowRenderView.NearClipPlane = nearClip;
            shadowRenderView.FarClipPlane = farClip;

            context.RenderSystem.Views.Add(shadowRenderView);
            context.VisibilityGroup.TryCollect(shadowRenderView);
        }

        private sealed class ProjectorShadowMapShaderData : ILightShadowMapShaderData
        {
            public Texture Texture;
            public float DepthBias;
            public float OffsetScale;
            public Vector2 DepthRange;
            public Matrix WorldToShadowCascadeUV;
            public Matrix ViewMatrix;
            public Matrix ProjectionMatrix;
        }

        private sealed class ProjectorShadowMapGroupShaderData : LightShadowMapShaderGroupDataBase
        {
            private const string ShaderName = "ShadowMapReceiverSpot";

            private Matrix[] worldToShadowCascadeUV = Array.Empty<Matrix>();
            private Matrix[] inverseWorldToShadowCascadeUV = Array.Empty<Matrix>();
            private Vector2[] depthRanges = Array.Empty<Vector2>();
            private float[] depthBiases = Array.Empty<float>();
            private float[] offsetScales = Array.Empty<float>();

            private Texture shadowMapTexture;
            private Vector2 shadowMapTextureSize;
            private Vector2 shadowMapTextureTexelSize;

            private ObjectParameterKey<Texture> shadowMapTextureKey;
            private ValueParameterKey<Matrix> worldToShadowCascadeUVsKey;
            private ValueParameterKey<Matrix> inverseWorldToShadowCascadeUVsKey;
            private ValueParameterKey<Vector2> depthRangesKey;
            private ValueParameterKey<float> depthBiasesKey;
            private ValueParameterKey<float> offsetScalesKey;
            private ValueParameterKey<Vector2> shadowMapTextureSizeKey;
            private ValueParameterKey<Vector2> shadowMapTextureTexelSizeKey;

            public ProjectorShadowMapGroupShaderData(LightShadowType shadowType) : base(shadowType)
            {
            }

            public override ShaderClassSource CreateShaderSource(int lightCurrentCount)
            {
                return new ShaderClassSource(ShaderName, lightCurrentCount, (ShadowType & LightShadowType.Debug) != 0);
            }

            public override void UpdateLayout(string compositionName)
            {
                shadowMapTextureKey = ShadowMapKeys.ShadowMapTexture.ComposeWith(compositionName);
                shadowMapTextureSizeKey = ShadowMapKeys.TextureSize.ComposeWith(compositionName);
                shadowMapTextureTexelSizeKey = ShadowMapKeys.TextureTexelSize.ComposeWith(compositionName);
                worldToShadowCascadeUVsKey = ShadowReceiverKeys.WorldToShadowCascadeUV.ComposeWith(compositionName);
                inverseWorldToShadowCascadeUVsKey = ShadowReceiverKeys.InverseWorldToShadowCascadeUV.ComposeWith(compositionName);
                depthRangesKey = ShadowReceiverKeys.DepthRanges.ComposeWith(compositionName);
                depthBiasesKey = ShadowReceiverKeys.DepthBiases.ComposeWith(compositionName);
                offsetScalesKey = ShadowReceiverKeys.OffsetScales.ComposeWith(compositionName);
            }

            public override void UpdateLightCount(int lightLastCount, int lightCurrentCount)
            {
                base.UpdateLightCount(lightLastCount, lightCurrentCount);

                Array.Resize(ref worldToShadowCascadeUV, lightCurrentCount);
                Array.Resize(ref inverseWorldToShadowCascadeUV, lightCurrentCount);
                Array.Resize(ref depthRanges, lightCurrentCount);
                Array.Resize(ref depthBiases, lightCurrentCount);
                Array.Resize(ref offsetScales, lightCurrentCount);
            }

            public override void ApplyDrawParameters(RenderDrawContext context, ParameterCollection parameters, FastListStruct<LightDynamicEntry> currentLights, ref BoundingBoxExt boundingBox)
            {
                var box = (BoundingBox)boundingBox;
                bool shadowMapCreated = false;
                int lightIndex = 0;

                for (int i = 0; i < currentLights.Count && lightIndex < worldToShadowCascadeUV.Length; ++i)
                {
                    var lightEntry = currentLights[i];
                    var light = lightEntry.Light;

                    if (!light.BoundingBox.Intersects(ref box))
                        continue;

                    var data = (ProjectorShadowMapShaderData)lightEntry.ShadowMapTexture.ShaderData;
                    worldToShadowCascadeUV[lightIndex] = data.WorldToShadowCascadeUV;
                    Matrix.Invert(ref data.WorldToShadowCascadeUV, out inverseWorldToShadowCascadeUV[lightIndex]);
                    depthBiases[lightIndex] = data.DepthBias;
                    offsetScales[lightIndex] = data.OffsetScale;
                    depthRanges[lightIndex] = data.DepthRange;

                    if (!shadowMapCreated)
                    {
                        shadowMapTexture = data.Texture;
                        if (shadowMapTexture != null)
                        {
                            shadowMapTextureSize = new Vector2(shadowMapTexture.Width, shadowMapTexture.Height);
                            shadowMapTextureTexelSize = 1.0f / shadowMapTextureSize;
                        }
                        shadowMapCreated = true;
                    }

                    lightIndex++;
                }

                parameters.Set(shadowMapTextureKey, shadowMapTexture);
                parameters.Set(shadowMapTextureSizeKey, shadowMapTextureSize);
                parameters.Set(shadowMapTextureTexelSizeKey, shadowMapTextureTexelSize);
                parameters.Set(worldToShadowCascadeUVsKey, worldToShadowCascadeUV);
                parameters.Set(inverseWorldToShadowCascadeUVsKey, inverseWorldToShadowCascadeUV);
                parameters.Set(depthRangesKey, depthRanges);
                parameters.Set(depthBiasesKey, depthBiases);
                parameters.Set(offsetScalesKey, offsetScales);
            }
        }
    }
}
