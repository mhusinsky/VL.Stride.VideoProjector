using System;
using System.ComponentModel;
using Stride.Core;
using Stride.Core.Mathematics;
using Stride.Graphics;
using Stride.Rendering;
using Stride.Rendering.Lights;

namespace VL.Stride.VideoProjector
{
    /// <summary>How the light gets weaker with distance.</summary>
    public enum ProjectorAttenuation
    {
        /// <summary>No falloff: the image is equally bright at every distance up to the far plane.</summary>
        None = 0,
        /// <summary>Physical falloff (ReferenceDistance / distance)²: at ReferenceDistance the light has exactly its color/intensity.</summary>
        InverseSquare = 1,
        /// <summary>Stride's spot light falloff: 1/d², smoothly faded out towards the far plane of the projection.</summary>
        Range = 2,
    }

    /// <summary>Where the projected image is cut off.</summary>
    public enum ProjectorClipMode
    {
        /// <summary>Light only inside the frustum and only where the (scaled/offset) texture exists. Edge pixels are never repeated.</summary>
        FrustumAndTexture = 0,
        /// <summary>Light inside the whole frustum. Outside the texture the sampler's address mode decides (wrap, mirror, border...).</summary>
        FrustumOnly = 1,
    }

    /// <summary>Flips the projected image. The values match the TFlipMode generic of ProjectorLightGroup.sdsl.</summary>
    public enum ProjectorFlipMode
    {
        None = 0,
        FlipX = 1,
        FlipY = 2,
        FlipXY = 3,
    }

    /// <summary>
    /// A light that behaves like a video projector: it projects a texture into a perspective frustum given as a projection
    /// matrix (off-center for lens shift). Outside the image there is no light.
    /// Rendered by the projector renderers, which a ProjectorLightRenderers component registers in the scene.
    /// </summary>
    [DataContract("VL.Stride.VideoProjector.LightVideoProjector")]
    [Display("Video Projector")]
    public sealed class LightVideoProjector : ColorLightBase, IDirectLight
    {
        public LightVideoProjector()
        {
            Shadow = new LightStandardShadowMap()
            {
                Size = LightShadowMapSize.Medium,
                BiasParameters = { DepthBias = 0.001f },
            };
        }

        // ---------- Frustum ----------

        /// <summary>
        /// The projector's frustum: a right-handed perspective projection (clip depth 0..1), e.g. from Perspective (OffCenter).
        /// It also defines near and far plane, so the light ends where a frustum drawn with the same matrix ends.
        /// Any other matrix (e.g. the identity or an unconnected input) switches the light off.
        /// </summary>
        public Matrix Projection { get; set; }

        // ---------- Image ----------

        /// <summary>The projected image. Without a texture the frustum is lit with the plain color.</summary>
        [DefaultValue(null)]
        public Texture ProjectiveTexture { get; set; }

        /// <summary>Sampler of the image. Null: linear filtering, black border.</summary>
        [DefaultValue(null)]
        public SamplerState Sampler { get; set; }

        public Vector2 UVScale { get; set; } = Vector2.One;

        public Vector2 UVOffset { get; set; } = Vector2.Zero;

        /// <summary>0 = full resolution, 1 = smallest mip map. The texture needs mip maps for this to have an effect.</summary>
        [DefaultValue(0f)]
        public float MipMapScale { get; set; }

        [DefaultValue(ProjectorFlipMode.None)]
        public ProjectorFlipMode FlipMode { get; set; }

        /// <summary>Width of the faded border in UV units. 0 = sharp edge, like a real projector.</summary>
        [DefaultValue(0f)]
        public float TransitionArea { get; set; }

        [DefaultValue(ProjectorClipMode.FrustumAndTexture)]
        public ProjectorClipMode ClipMode { get; set; } = ProjectorClipMode.FrustumAndTexture;

        // ---------- Falloff ----------

        [DefaultValue(ProjectorAttenuation.None)]
        public ProjectorAttenuation Attenuation { get; set; } = ProjectorAttenuation.None;

        /// <summary>Distance at which InverseSquare attenuation gives exactly the light's color.</summary>
        [DefaultValue(3f)]
        public float ReferenceDistance { get; set; } = 3f;

        // ---------- Shadow ----------

        public LightStandardShadowMap Shadow { get; set; }

        LightShadowMap IDirectLight.Shadow => Shadow;

        // ---------- Values computed in Update, used by the renderers ----------

        /// <summary>False while Projection is not a valid perspective projection: the light is off.</summary>
        [DataMemberIgnore] public bool HasValidProjection { get; private set; }

        [DataMemberIgnore] internal Matrix View = Matrix.Identity;
        /// <summary>Projection used for rendering (shadow map). A small dummy frustum while Projection is invalid.</summary>
        [DataMemberIgnore] internal Matrix RenderProjection = Matrix.Identity;
        [DataMemberIgnore] internal Matrix ViewProjection = Matrix.Identity;
        /// <summary>World to projector clip space for the light shader. All zero while Projection is invalid, which masks out every pixel.</summary>
        [DataMemberIgnore] internal Matrix WorldToProjector;
        [DataMemberIgnore] internal float ComputedNear;
        [DataMemberIgnore] internal float ComputedFar;
        [DataMemberIgnore] internal float InvSquareRange;
        [DataMemberIgnore] internal float FarPlaneRadius;
        [DataMemberIgnore] internal float FarthestCornerDistance;
        [DataMemberIgnore] internal BoundingBox Bounds;
        [DataMemberIgnore] internal bool HasComputedBounds;

        [DataMemberIgnore] private bool traced;
        [DataMemberIgnore] private int traceFrames;
        [DataMemberIgnore] private bool? lastValid;

        public override bool Update(RenderLight light)
        {
            if (!traced)
            {
                traced = true;
                Rendering.VideoProjectorModule.Trace($"LightVideoProjector.Update: light is in a scene (position {light.WorldMatrix.TranslationVector}).");
            }
            if (Rendering.VideoProjectorModule.IsTracing && ++traceFrames % 300 == 10)
                ProjectorLightRenderers.TraceSceneState();

            var world = ProjectorFrustum.RemoveScale(light.WorldMatrix);
            View = Matrix.Invert(world);

            // The projection defines the whole frustum, including near and far plane, so the light ends exactly
            // where a frustum drawn with the same matrix ends.
            var valid = ProjectorFrustum.IsValidProjection(Projection);
            if (valid != lastValid)
            {
                if (!valid)
                    Rendering.VideoProjectorModule.Log.Warning("LightVideoProjector: Projection is not a right-handed perspective projection with depth 0..1 (e.g. not connected). The light is off.");
                lastValid = valid;
            }
            HasValidProjection = valid;

            if (valid)
            {
                RenderProjection = Projection;
                ProjectorFrustum.GetNearFar(RenderProjection, out ComputedNear, out ComputedFar);
            }
            else
            {
                // Tiny dummy frustum, so bounds and the shadow map stay well defined; WorldToProjector keeps the light dark.
                ComputedNear = 0.01f;
                ComputedFar = 0.02f;
                RenderProjection = Matrix.PerspectiveFovRH(1f, 1f, ComputedNear, ComputedFar);
            }

            ViewProjection = View * RenderProjection;
            WorldToProjector = valid ? ViewProjection : default;
            InvSquareRange = 1f / (ComputedFar * ComputedFar);

            if (Rendering.VideoProjectorModule.IsTracing && traceFrames % 300 == 10)
                Rendering.VideoProjectorModule.Trace($"Projection: valid {valid}, near {ComputedNear}, far {ComputedFar}, " +
                    $"M33 {Projection.M33} M34 {Projection.M34} M43 {Projection.M43} M44 {Projection.M44}");

            // Exact bounds from the frustum corners
            Span<Vector3> corners = stackalloc Vector3[8];
            ProjectorFrustum.GetCorners(ViewProjection, corners);

            var position = world.TranslationVector;
            var box = new BoundingBox(position, position);
            var farCenter = Vector3.Zero;
            FarthestCornerDistance = 0f;
            for (int i = 0; i < 8; i++)
            {
                var c = corners[i];
                if (!float.IsFinite(c.X) || !float.IsFinite(c.Y) || !float.IsFinite(c.Z))
                {
                    HasComputedBounds = false;
                    return true;
                }
                BoundingBox.Merge(ref box, ref c, out box);
                FarthestCornerDistance = MathF.Max(FarthestCornerDistance, Vector3.Distance(position, c));
                if (i >= 4)
                    farCenter += c * 0.25f;
            }

            FarPlaneRadius = 0f;
            for (int i = 4; i < 8; i++)
                FarPlaneRadius = MathF.Max(FarPlaneRadius, Vector3.Distance(farCenter, corners[i]));

            Bounds = box;
            HasComputedBounds = true;
            return true;
        }

        public bool HasBoundingBox => true;

        public BoundingBox ComputeBounds(Vector3 position, Vector3 direction)
        {
            if (HasComputedBounds)
                return Bounds;

            // Conservative fallback: a cube around the lens that contains every possible frustum corner
            var r = MathF.Max(FarthestCornerDistance, ComputedFar * 2f);
            return new BoundingBox(position - new Vector3(r), position + new Vector3(r));
        }

        public float ComputeScreenCoverage(RenderView renderView, Vector3 position, Vector3 direction)
        {
            // Same rough approximation as Stride's LightSpot: a sphere around the image on the far plane.
            var targetPosition = new Vector4(position + direction * ComputedFar, 1.0f);
            Vector4.Transform(ref targetPosition, ref renderView.ViewProjection, out var projectedTarget);

            var d = MathF.Abs(projectedTarget.W) + 0.00001f;
            var r = MathF.Max(FarPlaneRadius, 0.001f);

            if (d < r)
                return Math.Max(renderView.ViewSize.X, renderView.ViewSize.Y);

            var coTanFovBy2 = renderView.Projection.M22;
            var pr = r * coTanFovBy2 / (MathF.Sqrt(d * d - r * r) + 0.00001f);
            return pr * Math.Max(renderView.ViewSize.X, renderView.ViewSize.Y);
        }
    }
}
