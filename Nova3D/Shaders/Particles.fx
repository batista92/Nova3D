#if OPENGL
    #define SV_POSITION POSITION
    #define VS_SHADERMODEL vs_3_0
    #define PS_SHADERMODEL ps_3_0
#else
    #define VS_SHADERMODEL vs_4_0_level_9_1
    #define PS_SHADERMODEL ps_4_0_level_9_1
#endif

// Instanced particles for ParticleRenderer (Nova3D.Rendering.Particles).
// Stream 0: one quad corner in [-1, 1]^2. Stream 1: one ParticleInstance per
// particle. Output is premultiplied (rgb * a, a); the renderer selects One/One
// (additive) or One/InverseSourceAlpha (premultiplied alpha) and DepthRead.
// The pass writes no depth and reads no shadow map: one sampler.

float4x4 ViewProjection;
float3 CameraPosition;
float3 CameraRight;
float3 CameraUp;
float2 AtlasGrid = float2(1, 1);
// 1 when the texture color is already multiplied by its alpha.
float TexturePremultiplied = 0;

texture ParticleTexture;
sampler2D ParticleSampler = sampler_state
{
    Texture = <ParticleTexture>;
    MinFilter = Linear; MagFilter = Linear; MipFilter = Linear;
    AddressU = Clamp; AddressV = Clamp;
};

struct VSIn
{
    float2 Corner : POSITION0;
    float3 Center : TEXCOORD1;
    float3 Velocity : TEXCOORD2;
    // x = size, y = rotation (radians), z = streak seconds (0 = billboard), w = atlas frame
    float4 Shape : TEXCOORD3;
    float4 Color : COLOR0;
};

struct VSOut
{
    float4 Position : SV_POSITION;
    float4 Color : COLOR0;
    float2 TexCoord : TEXCOORD0;
};

VSOut VSParticles(VSIn input)
{
    VSOut output;
    float size = input.Shape.x;

    // Billboard: camera-facing quad rotated by Shape.y.
    float s = sin(input.Shape.y);
    float c = cos(input.Shape.y);
    float2 corner = float2(input.Corner.x * c - input.Corner.y * s, input.Corner.x * s + input.Corner.y * c);
    float3 billboard = input.Center + (CameraRight * corner.x + CameraUp * corner.y) * (size * 0.5);

    // Velocity streak: the head sits at the particle, the tail trails behind it.
    // Both paths are always evaluated (the compiler flattens branches and
    // selects into blends), so every term must stay finite for a billboard's
    // zero axis: rsqrt(0) = inf and 0 * inf = NaN would discard the quad.
    // Keep epsilons >= 0.000001: the DesktopGL translation prints shader
    // constants with six decimals, so a smaller literal becomes 0.
    float3 axis = input.Velocity * input.Shape.z;
    float axisLengthSquared = dot(axis, axis);
    float inverseAxisLength = rsqrt(max(axisLengthSquared, 0.000001));
    float axisLength = axisLengthSquared * inverseAxisLength;
    float3 direction = axis * inverseAxisLength;
    float3 side = cross(direction, CameraPosition - input.Center);
    float sideLengthSquared = dot(side, side);
    side = lerp(CameraRight, side * rsqrt(max(sideLengthSquared, 0.000001)), step(0.000001, sideLengthSquared));
    float halfLength = max(axisLength, size) * 0.5;
    float3 streak = input.Center - direction * halfLength + direction * (input.Corner.y * halfLength) +
        side * (input.Corner.x * size * 0.5);

    // Streak only with a stretch and a non-zero velocity.
    float isStreak = step(0.001, axisLength) * step(0.000001, input.Shape.z);
    float3 world = lerp(billboard, streak, isStreak);
    output.Position = mul(float4(world, 1), ViewProjection);

    float2 uv = float2(input.Corner.x * 0.5 + 0.5, 0.5 - input.Corner.y * 0.5);
    float row = floor(input.Shape.w / AtlasGrid.x);
    float column = input.Shape.w - row * AtlasGrid.x;
    output.TexCoord = (uv + float2(column, row)) / AtlasGrid;
    output.Color = input.Color;
    return output;
}

float4 PSParticles(VSOut input) : COLOR0
{
    float4 texel = tex2D(ParticleSampler, input.TexCoord);
    float3 rgb = lerp(texel.rgb * texel.a, texel.rgb, TexturePremultiplied);
    float alpha = texel.a * input.Color.a;
    return float4(rgb * input.Color.rgb * input.Color.a, alpha);
}

technique Particles
{
    pass P0
    {
        VertexShader = compile VS_SHADERMODEL VSParticles();
        PixelShader = compile PS_SHADERMODEL PSParticles();
    }
}
