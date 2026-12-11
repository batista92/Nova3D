using Microsoft.Xna.Framework;

namespace Nova3D.Rendering.Shadows;

/// <summary>
/// CPU half of <see cref="CascadedShadowMap.Update"/>: splits the camera frustum
/// and fits one light view-projection per cascade. Every array is allocated once,
/// so a steady-state fit allocates no managed memory. It owns no GPU resource and
/// is tested without a <c>GraphicsDevice</c>.
/// </summary>
internal sealed class CascadeFrustumFitter
{
    public const int CascadeCount = CascadedShadowMap.CascadeCount;

    private readonly BoundingFrustum _cameraFrustum = new(Matrix.Identity);
    private readonly Vector3[] _cameraCorners = new Vector3[8];
    private readonly Vector3[] _sliceCorners = new Vector3[8];

    public Matrix[] LightViewProjections { get; } = new Matrix[CascadeCount];
    public float[] Splits { get; } = new float[CascadeCount];
    public float[] BlendStarts { get; } = new float[CascadeCount];
    public float DebugMaxXY { get; private set; }
    public float DebugMinZ { get; private set; }
    public float DebugMaxZ { get; private set; }

    public void Fit(Camera3D camera, Vector3 lightDirection, int resolution, float splitLambda,
        float blendStart, float depthPadding)
    {
        var near = camera.NearPlane;
        var far = camera.FarPlane;
        for (var i = 1; i <= CascadeCount; i++)
        {
            var ratio = i / (float)CascadeCount;
            Splits[i - 1] = MathHelper.Lerp(near + (far - near) * ratio,
                near * MathF.Pow(far / near, ratio), splitLambda);
        }

        // The BoundingFrustum.Matrix setter rebuilds planes and corners in place;
        // Camera3D.Frustum and GetCorners() would allocate a frustum and arrays.
        _cameraFrustum.Matrix = camera.ViewProjection;
        _cameraFrustum.GetCorners(_cameraCorners);
        var cameraCorners = _cameraCorners;
        var corners = _sliceCorners;
        DebugMaxXY = 0f;
        DebugMinZ = float.MaxValue;
        DebugMaxZ = float.MinValue;
        var previous = near;
        for (var cascade = 0; cascade < CascadeCount; cascade++)
        {
            var split = Splits[cascade];
            BlendStarts[cascade] = MathHelper.Lerp(previous, split, blendStart);
            var nearAmount = (previous - near) / (far - near);
            var farAmount = (split - near) / (far - near);
            for (var corner = 0; corner < 4; corner++)
            {
                corners[corner] = Vector3.Lerp(cameraCorners[corner], cameraCorners[corner + 4], nearAmount);
                corners[corner + 4] = Vector3.Lerp(cameraCorners[corner], cameraCorners[corner + 4], farAmount);
            }

            var center = Vector3.Zero;
            for (var corner = 0; corner < corners.Length; corner++) center += corners[corner];
            center /= 8f;
            var lightRight = Vector3.Normalize(Vector3.Cross(Vector3.Up, lightDirection));
            var lightUp = Vector3.Normalize(Vector3.Cross(lightDirection, lightRight));
            var lightView = Matrix.CreateLookAt(center - lightDirection * 5000f, center, lightUp);
            var min = new Vector3(float.MaxValue);
            var max = new Vector3(float.MinValue);
            for (var corner = 0; corner < corners.Length; corner++)
            {
                var lightSpace = Vector3.Transform(corners[corner], lightView);
                min = Vector3.Min(min, lightSpace);
                max = Vector3.Max(max, lightSpace);
            }

            var extent = MathF.Ceiling(MathF.Max(max.X - min.X, max.Y - min.Y) * 8f) / 16f;
            var texel = extent * 2f / resolution;
            var centerX = MathF.Round(((min.X + max.X) * 0.5f) / texel) * texel;
            var centerY = MathF.Round(((min.Y + max.Y) * 0.5f) / texel) * texel;
            var nearPlane = MathF.Max(1f, -max.Z - depthPadding);
            var farPlane = -min.Z + depthPadding;
            var lightProjection = Matrix.CreateOrthographicOffCenter(
                centerX - extent, centerX + extent, centerY - extent, centerY + extent,
                nearPlane, farPlane);
            LightViewProjections[cascade] = lightView * lightProjection;

            for (var corner = 0; corner < corners.Length; corner++)
            {
                var clip = Vector4.Transform(new Vector4(corners[corner], 1f), LightViewProjections[cascade]);
                var inverseW = 1f / clip.W;
                DebugMaxXY = MathF.Max(DebugMaxXY,
                    MathF.Max(MathF.Abs(clip.X * inverseW), MathF.Abs(clip.Y * inverseW)));
                DebugMinZ = MathF.Min(DebugMinZ, clip.Z * inverseW);
                DebugMaxZ = MathF.Max(DebugMaxZ, clip.Z * inverseW);
            }
            previous = split;
        }
    }
}
