using System;
using System.Reflection;
using Stride.Core.Mathematics;
using Stride.Graphics;
using Stride.Rendering;

namespace VL.Stride.VideoProjector.Rendering
{
    /// <summary>
    /// Parameter keys of shaders/ProjectorLightGroup.sdsl.
    /// Stride's AssemblyProcessor normally generates these (*.sdsl.cs) and assigns their names.
    /// This project doesn't use it, so the keys are named and registered by hand, the same way VL.Stride does it (see GenericValueKeys).
    /// </summary>
    internal static class ProjectorLightGroupKeys
    {
        public const string ShaderName = "ProjectorLightGroup";

        public static readonly ValueParameterKey<Vector4> LightPositions = Value<Vector4>(nameof(LightPositions));
        public static readonly ValueParameterKey<Vector4> LightDirections = Value<Vector4>(nameof(LightDirections));
        public static readonly ValueParameterKey<Vector4> LightColors = Value<Vector4>(nameof(LightColors));
        public static readonly ValueParameterKey<Matrix> WorldToProjectorUV = Value<Matrix>(nameof(WorldToProjectorUV));
        public static readonly ValueParameterKey<Vector4> UVScaleOffset = Value<Vector4>(nameof(UVScaleOffset));
        public static readonly ValueParameterKey<Vector4> ProjectionParams = Value<Vector4>(nameof(ProjectionParams));

        public static readonly ObjectParameterKey<Texture> ProjectionTexture = Object<Texture>(nameof(ProjectionTexture));
        public static readonly ObjectParameterKey<SamplerState> ProjectionSampler = Object<SamplerState>(nameof(ProjectionSampler));

        private static ValueParameterKey<T> Value<T>(string member) where T : struct
        {
            var name = $"{ShaderName}.{member}";
            if (ParameterKeys.FindByName(name) is ValueParameterKey<T> existing)
                return existing;
            var key = ParameterKeys.NewValue<T>(default, name);
            ParameterKeys.Merge(key, typeof(ProjectorLightGroupKeys), name);
            return key;
        }

        private static ObjectParameterKey<T> Object<T>(string member)
        {
            var name = $"{ShaderName}.{member}";
            if (ParameterKeys.FindByName(name) is ObjectParameterKey<T> existing)
                return existing;
            var key = ParameterKeys.NewObject<T>(default, name);
            ParameterKeys.Merge(key, typeof(ProjectorLightGroupKeys), name);
            return key;
        }
    }

    /// <summary>
    /// Keys of Stride's shadow receiver shaders (ShadowMapReceiverBase), which we reuse unchanged.
    /// The generated class Stride.Rendering.Shadows.ShadowMapReceiverBaseKeys is internal, so it is reached through reflection.
    /// The keys are looked up by name as a fallback.
    /// </summary>
    internal static class ShadowReceiverKeys
    {
        private static readonly Type internalKeysType =
            typeof(global::Stride.Rendering.Shadows.ShadowMapRenderer).Assembly.GetType("Stride.Rendering.Shadows.ShadowMapReceiverBaseKeys");

        public static readonly ValueParameterKey<Matrix> WorldToShadowCascadeUV = Get<Matrix>(nameof(WorldToShadowCascadeUV));
        public static readonly ValueParameterKey<Matrix> InverseWorldToShadowCascadeUV = Get<Matrix>(nameof(InverseWorldToShadowCascadeUV));
        public static readonly ValueParameterKey<Vector2> DepthRanges = Get<Vector2>(nameof(DepthRanges));
        public static readonly ValueParameterKey<float> DepthBiases = Get<float>(nameof(DepthBiases));
        public static readonly ValueParameterKey<float> OffsetScales = Get<float>(nameof(OffsetScales));

        private static ValueParameterKey<T> Get<T>(string member) where T : struct
        {
            var field = internalKeysType?.GetField(member, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (field?.GetValue(null) is ValueParameterKey<T> key)
                return key;

            var name = $"ShadowMapReceiverBase.{member}";
            if (ParameterKeys.FindByName(name) is ValueParameterKey<T> byName)
                return byName;

            throw new InvalidOperationException($"Stride shadow parameter key '{name}' not found. Stride version mismatch?");
        }
    }
}
