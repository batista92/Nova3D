#if OPENGL
    #define SV_POSITION POSITION
    #define VS_SHADERMODEL vs_3_0
    #define PS_SHADERMODEL ps_3_0
#else
    #define VS_SHADERMODEL vs_4_0_level_9_1
    // The complete PBR + CSM pixel path exceeds the level_9_1 temporary
    // register budget. Nova3D's PBR path requires HiDef and shader model 4.
    #define PS_SHADERMODEL ps_4_0
#endif

float4x4 World;
float4x4 WorldInverseTranspose;
float4x4 View;
float4x4 Projection;
float4x4 LightViewProjection0;
float4x4 LightViewProjection1;
float4x4 LightViewProjection2;
float4x4 LightViewProjection3;
#define MAX_JOINTS 48
float4x4 JointPalette[MAX_JOINTS];
float3 CameraPosition;
float3 LightDirection;
float3 LightColor;
float3 Albedo;
float Metallic;
float Roughness;
float AmbientOcclusion;
float MaxReflectionLod;
float Exposure;
float DebugView;
float2 ShadowMapTexelSize;
float4 CascadeSplits;
float4 CascadeBlendStarts;
float ShowCascades;
float HasBaseColorTexture;
float HasNormalTexture;
float HasMetallicRoughnessTexture;
float HasOcclusionTexture;
float NormalScale;
float OcclusionStrength;
// ImageBasedLighting.Scale (Intensity * Tint) minus 1: the ambient (IBL) term is
// multiplied by 1 + EnvironmentScaleDelta. MonoGame ignores HLSL initialisers,
// so an unbound parameter is 0, which keeps the ambient unchanged.
float3 EnvironmentScaleDelta;

// Scene fog (Nova3D.Rendering.Atmosphere.SceneFog, bound by the materials).
// FogParameters: mode (0 off, 1 linear, 2 exponential, 3 exponential squared),
// density, linear start, linear end. FogHeight: base height, height falloff,
// max opacity. Unbound (zero) means off, and mode 0 returns exactly 0.
float3 FogColor;
float4 FogParameters;
float3 FogHeight;

texture BaseColorTexture;
sampler2D BaseColorSampler = sampler_state { Texture = <BaseColorTexture>; MinFilter = Linear; MagFilter = Linear; MipFilter = Linear; AddressU = Wrap; AddressV = Wrap; };
texture NormalTexture;
sampler2D NormalSampler = sampler_state { Texture = <NormalTexture>; MinFilter = Linear; MagFilter = Linear; MipFilter = Linear; AddressU = Wrap; AddressV = Wrap; };
texture MetallicRoughnessTexture;
sampler2D MetallicRoughnessSampler = sampler_state { Texture = <MetallicRoughnessTexture>; MinFilter = Linear; MagFilter = Linear; MipFilter = Linear; AddressU = Wrap; AddressV = Wrap; };
texture OcclusionTexture;
sampler2D OcclusionSampler = sampler_state { Texture = <OcclusionTexture>; MinFilter = Linear; MagFilter = Linear; MipFilter = Linear; AddressU = Wrap; AddressV = Wrap; };

texture ShadowMap0;
sampler2D ShadowSampler0 = sampler_state
{
    Texture = <ShadowMap0>;
    MinFilter = Point;
    MagFilter = Point;
    MipFilter = None;
    AddressU = Clamp;
    AddressV = Clamp;
};
texture ShadowMap1;
sampler2D ShadowSampler1 = sampler_state { Texture = <ShadowMap1>; MinFilter = Point; MagFilter = Point; MipFilter = None; AddressU = Clamp; AddressV = Clamp; };
texture ShadowMap2;
sampler2D ShadowSampler2 = sampler_state { Texture = <ShadowMap2>; MinFilter = Point; MagFilter = Point; MipFilter = None; AddressU = Clamp; AddressV = Clamp; };
texture ShadowMap3;
sampler2D ShadowSampler3 = sampler_state { Texture = <ShadowMap3>; MinFilter = Point; MagFilter = Point; MipFilter = None; AddressU = Clamp; AddressV = Clamp; };

texture IrradianceMap;
samplerCUBE IrradianceSampler = sampler_state
{
    Texture = <IrradianceMap>;
    MinFilter = Linear;
    MagFilter = Linear;
    MipFilter = Linear;
    AddressU = Clamp;
    AddressV = Clamp;
};

texture PrefilteredMap;
samplerCUBE PrefilteredSampler = sampler_state
{
    Texture = <PrefilteredMap>;
    MinFilter = Linear;
    MagFilter = Linear;
    MipFilter = Linear;
    AddressU = Clamp;
    AddressV = Clamp;
};

texture BrdfLut;
sampler2D BrdfSampler = sampler_state
{
    Texture = <BrdfLut>;
    MinFilter = Linear;
    MagFilter = Linear;
    MipFilter = None;
    AddressU = Clamp;
    AddressV = Clamp;
};

static const float PI = 3.14159265359;

struct VertexShaderInput
{
    float4 Position : POSITION0;
    float3 Normal : NORMAL0;
    float2 TextureCoordinate : TEXCOORD0;
};

struct SkinnedVertexShaderInput
{
    float4 Position : POSITION0;
    float3 Normal : NORMAL0;
    float2 TextureCoordinate : TEXCOORD0;
    float4 Joints : BLENDINDICES0;
    float4 Weights : BLENDWEIGHT0;
};

struct VertexShaderOutput
{
    float4 Position : SV_POSITION;
    float3 WorldPosition : TEXCOORD0;
    float3 Normal : TEXCOORD1;
    float4 LightPosition0 : TEXCOORD2;
    float4 LightPosition1 : TEXCOORD3;
    float4 LightPosition2 : TEXCOORD4;
    float4 LightPosition3 : TEXCOORD5;
    float ViewDepth : TEXCOORD6;
    float2 TextureCoordinate : TEXCOORD7;
};

VertexShaderOutput BuildVertexOutput(float4 localPosition, float3 localNormal,
                                    float2 textureCoordinate)
{
    VertexShaderOutput output;
    float4 worldPosition = mul(localPosition, World);
    output.WorldPosition = worldPosition.xyz;
    output.Normal = normalize(mul(float4(localNormal, 0.0), WorldInverseTranspose).xyz);
    output.LightPosition0 = mul(worldPosition, LightViewProjection0);
    output.LightPosition1 = mul(worldPosition, LightViewProjection1);
    output.LightPosition2 = mul(worldPosition, LightViewProjection2);
    output.LightPosition3 = mul(worldPosition, LightViewProjection3);
    output.ViewDepth = -mul(worldPosition, View).z;
    output.TextureCoordinate = textureCoordinate;
    output.Position = mul(mul(worldPosition, View), Projection);
    return output;
}

VertexShaderOutput VertexShaderFunction(VertexShaderInput input)
{
    return BuildVertexOutput(input.Position, input.Normal, input.TextureCoordinate);
}

VertexShaderOutput SkinnedVertexShaderFunction(SkinnedVertexShaderInput input)
{
    float4x4 skin = JointPalette[(int)input.Joints.x] * input.Weights.x +
                    JointPalette[(int)input.Joints.y] * input.Weights.y +
                    JointPalette[(int)input.Joints.z] * input.Weights.z +
                    JointPalette[(int)input.Joints.w] * input.Weights.w;
    float4 localPosition = mul(input.Position, skin);
    float3 localNormal = mul(float4(input.Normal, 0.0), skin).xyz;
    return BuildVertexOutput(localPosition, localNormal, input.TextureCoordinate);
}

// Static glTF instancing (InstancedGltfModelBatch). World stays the glTF node
// transform; each instance adds its placement in vertex stream 1, using the
// same TEXCOORD1-4 row layout as InstanceTransform and InstancedShadow.fx.
struct InstancedVertexShaderInput
{
    float4 Position : POSITION0;
    float3 Normal : NORMAL0;
    float2 TextureCoordinate : TEXCOORD0;
    float4 InstanceRow0 : TEXCOORD1;
    float4 InstanceRow1 : TEXCOORD2;
    float4 InstanceRow2 : TEXCOORD3;
    float4 InstanceRow3 : TEXCOORD4;
};

VertexShaderOutput InstancedVertexShaderFunction(InstancedVertexShaderInput input)
{
    float4x4 instance = float4x4(input.InstanceRow0, input.InstanceRow1,
                                 input.InstanceRow2, input.InstanceRow3);
    float4 worldPosition = mul(mul(input.Position, World), instance);
    // Normals use the inverse transpose of node * instance. The node part is
    // WorldInverseTranspose; the instance part is the cofactor matrix of its
    // upper 3x3 (inverse transpose scaled by a positive determinant, because
    // the batch rejects mirrored placements), so non-uniform instance scale
    // keeps correct normals without a per-instance CPU inverse.
    float3 r0 = input.InstanceRow0.xyz;
    float3 r1 = input.InstanceRow1.xyz;
    float3 r2 = input.InstanceRow2.xyz;
    float3x3 instanceCofactor = float3x3(cross(r1, r2), cross(r2, r0), cross(r0, r1));
    float3 nodeNormal = mul(float4(input.Normal, 0.0), WorldInverseTranspose).xyz;

    VertexShaderOutput output;
    output.WorldPosition = worldPosition.xyz;
    output.Normal = normalize(mul(nodeNormal, instanceCofactor));
    output.LightPosition0 = mul(worldPosition, LightViewProjection0);
    output.LightPosition1 = mul(worldPosition, LightViewProjection1);
    output.LightPosition2 = mul(worldPosition, LightViewProjection2);
    output.LightPosition3 = mul(worldPosition, LightViewProjection3);
    output.ViewDepth = -mul(worldPosition, View).z;
    output.TextureCoordinate = input.TextureCoordinate;
    output.Position = mul(mul(worldPosition, View), Projection);
    return output;
}

float SampleShadowPcf(sampler2D shadowSampler, float4 lightPosition, float bias)
{
    float3 projected = lightPosition.xyz / lightPosition.w;
    float2 uv = projected.xy * 0.5 + 0.5;
    uv.y = 1.0 - uv.y;
    float currentDepth = projected.z;

    if (uv.x <= 0.0 || uv.x >= 1.0 || uv.y <= 0.0 || uv.y >= 1.0 ||
        currentDepth <= 0.0 || currentDepth >= 1.0)
        return 1.0;

    float visibility = 0.0;
    for (int y = -1; y <= 1; y++)
    for (int x = -1; x <= 1; x++)
    {
        float2 sampleUv = uv + float2(x, y) * ShadowMapTexelSize;
        float storedDepth = tex2Dlod(shadowSampler, float4(sampleUv, 0.0, 0.0)).r;
        visibility += currentDepth - bias <= storedDepth ? 1.0 : 0.0;
    }
    return visibility / 9.0;
}

float CalculateCascadedShadow(VertexShaderOutput input, float nDotL, out int cascadeIndex)
{
    cascadeIndex = input.ViewDepth < CascadeSplits.x ? 0 :
                   input.ViewDepth < CascadeSplits.y ? 1 :
                   input.ViewDepth < CascadeSplits.z ? 2 : 3;
    if (nDotL <= 0.0)
        return 1.0;

    float bias = max(0.00045 * (1.0 - nDotL), 0.00008);
    if (cascadeIndex == 0)
    {
        float visibility = SampleShadowPcf(ShadowSampler0, input.LightPosition0, bias);
        if (input.ViewDepth > CascadeBlendStarts.x)
        {
            float nextVisibility = SampleShadowPcf(ShadowSampler1, input.LightPosition1, bias);
            float blend = saturate((input.ViewDepth - CascadeBlendStarts.x) /
                                   (CascadeSplits.x - CascadeBlendStarts.x));
            visibility = lerp(visibility, nextVisibility, blend);
        }
        return visibility;
    }
    if (cascadeIndex == 1)
    {
        float visibility = SampleShadowPcf(ShadowSampler1, input.LightPosition1, bias);
        if (input.ViewDepth > CascadeBlendStarts.y)
        {
            float nextVisibility = SampleShadowPcf(ShadowSampler2, input.LightPosition2, bias);
            float blend = saturate((input.ViewDepth - CascadeBlendStarts.y) /
                                   (CascadeSplits.y - CascadeBlendStarts.y));
            visibility = lerp(visibility, nextVisibility, blend);
        }
        return visibility;
    }
    if (cascadeIndex == 2)
    {
        float visibility = SampleShadowPcf(ShadowSampler2, input.LightPosition2, bias);
        if (input.ViewDepth > CascadeBlendStarts.z)
        {
            float nextVisibility = SampleShadowPcf(ShadowSampler3, input.LightPosition3, bias);
            float blend = saturate((input.ViewDepth - CascadeBlendStarts.z) /
                                   (CascadeSplits.z - CascadeBlendStarts.z));
            visibility = lerp(visibility, nextVisibility, blend);
        }
        return visibility;
    }
    return SampleShadowPcf(ShadowSampler3, input.LightPosition3, bias);
}

// Same expression in every Nova3D forward shader and in SceneFog.Evaluate.
// MojoShader flattens selects, so both sides of each one stay finite.
float SceneFogFactor(float3 worldPosition)
{
    float distanceToCamera = length(worldPosition - CameraPosition);
    float h0 = max(CameraPosition.y - FogHeight.x, 0.0);
    float h1 = max(worldPosition.y - FogHeight.x, 0.0);
    float e0 = exp(-min(FogHeight.y * h0, 80.0));
    float e1 = exp(-min(FogHeight.y * h1, 80.0));
    float dh = FogHeight.y * (h1 - h0);
    float safeDh = abs(dh) > 0.0001 ? dh : 0.0001;
    float heightScale = abs(dh) > 0.0001 ? (e0 - e1) / safeDh : e0;
    float opticalDepth = min(FogParameters.y * distanceToCamera * heightScale, 80.0);
    float linearFog = saturate((distanceToCamera - FogParameters.z) /
                               max(FogParameters.w - FogParameters.z, 0.0001)) * heightScale;
    float exponentialFog = 1.0 - exp(-opticalDepth);
    float squaredFog = 1.0 - exp(-opticalDepth * opticalDepth);
    float fog = FogParameters.x < 1.5 ? linearFog : FogParameters.x < 2.5 ? exponentialFog : squaredFog;
    return FogParameters.x < 0.5 ? 0.0 : saturate(fog) * FogHeight.z;
}

float DistributionGGX(float3 normal, float3 halfway, float roughness)
{
    float a = roughness * roughness;
    float a2 = a * a;
    float nDotH = max(dot(normal, halfway), 0.0);
    float denominator = nDotH * nDotH * (a2 - 1.0) + 1.0;
    return a2 / max(PI * denominator * denominator, 0.0001);
}

float GeometrySchlickGGX(float nDotDirection, float roughness)
{
    float r = roughness + 1.0;
    float k = (r * r) / 8.0;
    return nDotDirection / max(nDotDirection * (1.0 - k) + k, 0.0001);
}

float GeometrySmith(float3 normal, float3 viewDirection, float3 lightDirection, float roughness)
{
    return GeometrySchlickGGX(max(dot(normal, viewDirection), 0.0), roughness) *
           GeometrySchlickGGX(max(dot(normal, lightDirection), 0.0), roughness);
}

float3 FresnelSchlick(float cosine, float3 f0)
{
    return f0 + (1.0 - f0) * pow(saturate(1.0 - cosine), 5.0);
}

float3 FresnelSchlickRoughness(float cosine, float3 f0, float roughness)
{
    return f0 + (max(float3(1.0 - roughness, 1.0 - roughness, 1.0 - roughness), f0) - f0) *
           pow(saturate(1.0 - cosine), 5.0);
}

float4 PixelShaderFunction(VertexShaderOutput input) : COLOR0
{
    float3 normal = normalize(input.Normal);
    if (HasNormalTexture > 0.5)
    {
        float3 tangentNormal = tex2D(NormalSampler, input.TextureCoordinate).xyz * 2.0 - 1.0;
        tangentNormal.xy *= NormalScale;
        float3 dpdx = ddx(input.WorldPosition);
        float3 dpdy = ddy(input.WorldPosition);
        float2 duvdx = ddx(input.TextureCoordinate);
        float2 duvdy = ddy(input.TextureCoordinate);
        float determinant = duvdx.x * duvdy.y - duvdx.y * duvdy.x;
        if (abs(determinant) > 0.000001)
        {
            float3 tangent = normalize((dpdx * duvdy.y - dpdy * duvdx.y) / determinant);
            tangent = normalize(tangent - normal * dot(normal, tangent));
            float3 bitangent = normalize(cross(normal, tangent));
            normal = normalize(tangent * tangentNormal.x + bitangent * tangentNormal.y + normal * tangentNormal.z);
        }
    }
    float3 albedo = Albedo;
    if (HasBaseColorTexture > 0.5)
        albedo *= pow(max(tex2D(BaseColorSampler, input.TextureCoordinate).rgb, 0.0001), 2.2);
    float metallic = Metallic;
    float roughness = Roughness;
    if (HasMetallicRoughnessTexture > 0.5)
    {
        float4 metallicRoughnessSample = tex2D(MetallicRoughnessSampler, input.TextureCoordinate);
        roughness *= metallicRoughnessSample.g;
        metallic *= metallicRoughnessSample.b;
    }
    roughness = clamp(roughness, 0.045, 1.0);
    metallic = saturate(metallic);
    float ambientOcclusion = AmbientOcclusion;
    if (HasOcclusionTexture > 0.5)
        ambientOcclusion *= lerp(1.0, tex2D(OcclusionSampler, input.TextureCoordinate).r, OcclusionStrength);
    float3 viewDirection = normalize(CameraPosition - input.WorldPosition);
    float3 lightDirection = normalize(-LightDirection);
    float3 halfway = normalize(viewDirection + lightDirection);
    float3 f0 = lerp(float3(0.04, 0.04, 0.04), albedo, metallic);
    float3 fresnel = FresnelSchlick(max(dot(halfway, viewDirection), 0.0), f0);
    float distribution = DistributionGGX(normal, halfway, roughness);
    float geometry = GeometrySmith(normal, viewDirection, lightDirection, roughness);
    float3 numerator = distribution * geometry * fresnel;
    float denominator = 4.0 * max(dot(normal, viewDirection), 0.0) *
                        max(dot(normal, lightDirection), 0.0) + 0.0001;
    float3 specular = numerator / denominator;
    float3 diffuseWeight = (1.0 - fresnel) * (1.0 - metallic);
    float nDotL = max(dot(normal, lightDirection), 0.0);
    // Faces opostas a luz ja possuem contribuicao direta zero. Consultar o
    // shadow map nelas apenas cria auto-sombra sem efeito visual e desperdiça PCF.
    int cascadeIndex;
    float shadowVisibility = CalculateCascadedShadow(input, nDotL, cascadeIndex);
    float3 direct = (diffuseWeight * albedo / PI + specular) * LightColor * nDotL * shadowVisibility;
    float nDotV = max(dot(normal, viewDirection), 0.0);
    float3 ambientFresnel = FresnelSchlickRoughness(nDotV, f0, roughness);
    float3 ambientDiffuseWeight = (1.0 - ambientFresnel) * (1.0 - metallic);
    float3 irradiance = texCUBE(IrradianceSampler, normal).rgb;
    float3 diffuseIbl = irradiance * albedo;
    float3 reflection = reflect(-viewDirection, normal);
    float3 prefiltered = texCUBElod(PrefilteredSampler, float4(reflection, roughness * MaxReflectionLod)).rgb;
    float2 brdf = tex2D(BrdfSampler, float2(nDotV, roughness)).rg;
    float3 diffuseContribution = ambientDiffuseWeight * diffuseIbl * ambientOcclusion;
    float3 splitSum = ambientFresnel * brdf.x + brdf.y;
    float3 specularIbl = prefiltered * splitSum * ambientOcclusion;
    float3 ambient = (diffuseContribution + specularIbl) * (1.0 + EnvironmentScaleDelta);
    float3 color = (direct + ambient) * Exposure;

    // 1: albedo para dieletricos / F0 para metais; 2: luz direta;
    // 3: IBL difuso; 4: IBL especular. As teclas 1-5 selecionam a visao.
    if (DebugView > 0.5 && DebugView < 1.5)
        color = lerp(albedo, f0, metallic);
    else if (DebugView > 1.5 && DebugView < 2.5)
        color = direct * Exposure;
    else if (DebugView > 2.5 && DebugView < 3.5)
        color = diffuseContribution * Exposure;
    else if (DebugView > 3.5 && DebugView < 4.5)
        color = specularIbl * Exposure;
    else if (DebugView > 4.5 && DebugView < 5.5)
        color = ambientFresnel;
    else if (DebugView > 5.5 && DebugView < 6.5)
        color = prefiltered * Exposure;
    else if (DebugView > 6.5 && DebugView < 7.5)
        color = float3(brdf.x, brdf.y, 0.0);
    else if (DebugView > 7.5)
        color = float3(shadowVisibility, shadowVisibility, shadowVisibility);
    else if (ShowCascades > 0.5)
    {
        float3 cascadeColor = cascadeIndex == 0 ? float3(1.0, 0.2, 0.2) :
                              cascadeIndex == 1 ? float3(0.2, 1.0, 0.2) :
                              cascadeIndex == 2 ? float3(0.2, 0.45, 1.0) :
                                                  float3(1.0, 0.85, 0.2);
        color = lerp(color, cascadeColor, 0.35);
    }
    // Reinhard por luminancia preserva a cromaticidade dos condutores. A
    // versao por canal dessaturava reflexos HDR dourados ate ficarem cinza.
    float luminance = dot(color, float3(0.2126, 0.7152, 0.0722));
    color *= (luminance / (1.0 + luminance)) / max(luminance, 0.0001);
    // Fog blends in tone-mapped linear space: a fully fogged pixel writes
    // exactly FogColor (SceneFog.DisplayColor after the encode below).
    color = lerp(color, FogColor, DebugView < 0.5 ? SceneFogFactor(input.WorldPosition) : 0.0);
    color = pow(saturate(color), 1.0 / 2.2);
    return float4(color, 1.0);
}

technique PBR
{
    pass Pass0
    {
        VertexShader = compile VS_SHADERMODEL VertexShaderFunction();
        PixelShader = compile PS_SHADERMODEL PixelShaderFunction();
    }
}

technique PBRSkinned
{
    pass Pass0
    {
        VertexShader = compile VS_SHADERMODEL SkinnedVertexShaderFunction();
        PixelShader = compile PS_SHADERMODEL PixelShaderFunction();
    }
}

technique PBRInstanced
{
    pass Pass0
    {
        VertexShader = compile VS_SHADERMODEL InstancedVertexShaderFunction();
        PixelShader = compile PS_SHADERMODEL PixelShaderFunction();
    }
}
