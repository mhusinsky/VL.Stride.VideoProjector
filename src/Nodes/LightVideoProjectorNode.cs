using Stride.Core.Mathematics;
using Stride.Graphics;
using Stride.Rendering.Colors;
using Stride.Rendering.Lights;
using VL.Core;
using VL.Core.Import;

namespace VL.Stride.VideoProjector
{
    /// <summary>
    /// A light type that behaves like a video projector: a frustum given as a projection matrix (off-center for lens shift)
    /// and a projected texture with no light outside the image.
    /// Connect the output to the Type pin of a LightComponent and add a ProjectorLightRenderers component to the scene (e.g. to the same entity).
    /// </summary>
    /// <remarks>
    /// The inputs are grouped into the same operations as VL.Stride's ProjectorLight / VideoProjectorLight:
    /// SetupLight, SetShadow and SetupProjectiveTexture. Each of them can be called from a different operation of a patch.
    /// </remarks>
    [ProcessNode(Name = "LightVideoProjector", FragmentSelection = FragmentSelection.Explicit)]
    public sealed class LightVideoProjectorNode
    {
        private readonly LightVideoProjector light = new LightVideoProjector();

        [Fragment]
        public LightVideoProjectorNode()
        {
            light.Shadow.Enabled = false;
            Rendering.VideoProjectorModule.Trace("LightVideoProjector node created.");
        }

        /// <returns>The light type for LightComponent. Always the same instance.</returns>
        [Fragment(Order = 0, IsDefault = true)]
        public LightVideoProjector Update() => light;

        /// <param name="color">Light color (default white). The brightness comes from the Intensity of the LightComponent.</param>
        /// <param name="projection">The projector's frustum: a right-handed perspective projection with depth 0..1, e.g. from Perspective (OffCenter). It also defines near and far plane, so the light ends where a frustum drawn with the same matrix ends. Not connected or not a perspective projection: the light is off.</param>
        /// <param name="attenuation">Falloff with distance.</param>
        /// <param name="referenceDistance">Distance at which InverseSquare attenuation gives exactly the light's color.</param>
        [Fragment(Order = 1, IsDefault = true)]
        public void SetupLight(
            Optional<Color4> color = default,
            Matrix projection = default,
            ProjectorAttenuation attenuation = ProjectorAttenuation.None,
            float referenceDistance = 3f)
        {
            var colorValue = color.HasValue ? color.Value : Color4.White;
            if (light.Color is ColorRgbProvider rgb)
                rgb.Value = colorValue.ToColor3();
            else
                light.Color = new ColorRgbProvider(colorValue.ToColor3());

            light.Projection = projection;
            light.Attenuation = attenuation;
            light.ReferenceDistance = referenceDistance;
        }

        /// <param name="shadow">Shadow settings, e.g. from LightStandardShadowMap. Null disables shadows.</param>
        [Fragment(Order = 2, IsDefault = true)]
        public void SetShadow(LightStandardShadowMap shadow = null)
        {
            // Copy the shadow settings like VL.Stride's light nodes do, so one shadow node can feed several lights
            var s = light.Shadow;
            if (shadow != null)
            {
                s.Enabled = shadow.Enabled;
                s.Filter = shadow.Filter;
                s.Size = shadow.Size;
                s.BiasParameters.DepthBias = shadow.BiasParameters.DepthBias;
                s.BiasParameters.NormalOffsetScale = shadow.BiasParameters.NormalOffsetScale;
                s.Debug = shadow.Debug;
            }
            else
            {
                s.Enabled = false;
            }
        }

        /// <param name="projectiveTexture">The projected image. Without a texture the frustum is lit with the plain color.</param>
        /// <param name="uvScale">Scale of the texture coordinates (default 1, 1).</param>
        /// <param name="uvOffset">Offset of the texture coordinates.</param>
        /// <param name="mipMapScale">0 = full resolution, 1 = smallest mip map (texture needs mip maps).</param>
        /// <param name="transitionArea">Width of the faded border in UV units, like Transition Area of LightSpot. 0 = sharp edge.</param>
        /// <param name="flipMode">Flips the projected image.</param>
        /// <param name="sampler">Sampler of the image. Default: linear filtering, black border.</param>
        /// <param name="clipMode">FrustumAndTexture: no light outside the image (edge pixels are never repeated). FrustumOnly: the sampler's address mode decides outside the texture.</param>
        [Fragment(Order = 3, IsDefault = true)]
        public void SetupProjectiveTexture(
            Texture projectiveTexture = null,
            [Pin(Name = "UVScale")] Optional<Vector2> uvScale = default,
            [Pin(Name = "UVOffset")] Vector2 uvOffset = default,
            float mipMapScale = 0f,
            float transitionArea = 0f,
            ProjectorFlipMode flipMode = ProjectorFlipMode.None,
            SamplerState sampler = null,
            ProjectorClipMode clipMode = ProjectorClipMode.FrustumAndTexture)
        {
            light.ProjectiveTexture = projectiveTexture;
            light.UVScale = uvScale.HasValue ? uvScale.Value : Vector2.One;
            light.UVOffset = uvOffset;
            light.MipMapScale = mipMapScale;
            light.TransitionArea = transitionArea;
            light.FlipMode = flipMode;
            light.Sampler = sampler;
            light.ClipMode = clipMode;
        }
    }
}
