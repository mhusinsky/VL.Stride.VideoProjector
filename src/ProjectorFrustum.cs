using System;
using Stride.Core.Mathematics;

namespace VL.Stride.VideoProjector
{
    /// <summary>
    /// Math for a video projector frustum given as a projection matrix.
    /// Conventions: right-handed, the projector looks along its local -Z (like Stride cameras and lights), clip depth 0..1.
    /// </summary>
    public static class ProjectorFrustum
    {
        /// <summary>
        /// Near and far distance of a right-handed perspective projection matrix with depth range 0..1.
        /// </summary>
        public static void GetNearFar(in Matrix projection, out float nearPlane, out float farPlane)
        {
            // M33 = f / (n - f), M43 = n * f / (n - f)
            nearPlane = projection.M43 / projection.M33;
            farPlane = projection.M43 / (projection.M33 + 1f);
        }

        /// <summary>
        /// True if the matrix is a right-handed perspective projection with depth 0..1 whose near and far planes can be read:
        /// 0 &lt; near &lt; far, both finite.
        /// </summary>
        public static bool IsValidProjection(in Matrix projection)
        {
            if (MathF.Abs(projection.M34 + 1f) > 1e-4f || MathF.Abs(projection.M44) > 1e-6f)
                return false;
            GetNearFar(projection, out var nearPlane, out var farPlane);
            return float.IsFinite(nearPlane) && float.IsFinite(farPlane) && nearPlane > 0f && farPlane > nearPlane;
        }

        /// <summary>
        /// The 8 corners of the frustum in world space: near plane first (LB, RB, RT, LT), then far plane.
        /// </summary>
        public static void GetCorners(in Matrix viewProjection, Span<Vector3> corners)
        {
            if (corners.Length < 8)
                throw new ArgumentException("Needs room for 8 corners.", nameof(corners));

            var inverse = Matrix.Invert(viewProjection);
            for (int i = 0; i < 8; i++)
            {
                var z = i < 4 ? 0f : 1f;
                var j = i % 4;
                var x = j == 0 || j == 3 ? -1f : 1f;
                var y = j < 2 ? -1f : 1f;
                corners[i] = Vector3.TransformCoordinate(new Vector3(x, y, z), inverse);
            }
        }

        /// <summary>
        /// The 8 corners of the frustum in world space, as an array (e.g. for drawing it in VL).
        /// </summary>
        public static Vector3[] Corners(Matrix view, Matrix projection)
        {
            var corners = new Vector3[8];
            GetCorners(view * projection, corners);
            return corners;
        }

        /// <summary>
        /// World matrix with its scale removed. Scaling a projector's entity must not distort its view.
        /// </summary>
        public static Matrix RemoveScale(in Matrix world)
        {
            if (world.Decompose(out _, out Quaternion rotation, out Vector3 translation))
                return Matrix.RotationQuaternion(rotation) * Matrix.Translation(translation);
            return world;
        }
    }
}
