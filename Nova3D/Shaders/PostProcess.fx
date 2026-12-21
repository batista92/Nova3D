#if OPENGL
    #define SV_POSITION POSITION
    #define VS_SHADERMODEL vs_3_0
    #define PS_SHADERMODEL ps_3_0
    #define PS_GRADED_SHADERMODEL ps_3_0
#else
    #define VS_SHADERMODEL vs_4_0_level_9_1
    #define PS_SHADERMODEL ps_4_0_level_9_1
    // The graded composition exceeds the level_9_1 instruction budget; it is
    // HiDef-only like the PBR pixel path.
    #define PS_GRADED_SHADERMODEL ps_4_0
#endif

float4x4 MatrixTransform;
float2 SourceTexelSize;
float Exposure = 1.0;
float BloomStrength = 0.18;
texture Texture;
sampler2D SourceSampler = sampler_state { Texture=<Texture>; MinFilter=Linear; MagFilter=Linear; MipFilter=None; AddressU=Clamp; AddressV=Clamp; };
texture BloomTexture;
sampler2D BloomSampler = sampler_state { Texture=<BloomTexture>; MinFilter=Linear; MagFilter=Linear; MipFilter=None; AddressU=Clamp; AddressV=Clamp; };

struct VSIn { float4 Position:POSITION0; float4 Color:COLOR0; float2 TexCoord:TEXCOORD0; };
struct VSOut { float4 Position:SV_POSITION; float4 Color:COLOR0; float2 TexCoord:TEXCOORD0; };
VSOut VSMain(VSIn input) { VSOut o; o.Position=mul(input.Position,MatrixTransform); o.Color=input.Color; o.TexCoord=input.TexCoord; return o; }

float Luma(float3 c) { return dot(c,float3(0.2126,0.7152,0.0722)); }
float4 Extract(VSOut input):COLOR0
{
    float3 c=tex2D(SourceSampler,input.TexCoord).rgb;
    float contribution=saturate((Luma(c)-0.62)/0.38);
    return float4(c*contribution,1);
}

float4 BlurHorizontal(VSOut input):COLOR0
{
    float2 t=float2(SourceTexelSize.x,0); float3 c=tex2D(SourceSampler,input.TexCoord).rgb*0.227027;
    c+=(tex2D(SourceSampler,input.TexCoord+t*1.384615).rgb+tex2D(SourceSampler,input.TexCoord-t*1.384615).rgb)*0.316216;
    c+=(tex2D(SourceSampler,input.TexCoord+t*3.230769).rgb+tex2D(SourceSampler,input.TexCoord-t*3.230769).rgb)*0.070270;
    return float4(c,1);
}
float4 BlurVertical(VSOut input):COLOR0
{
    float2 t=float2(0,SourceTexelSize.y); float3 c=tex2D(SourceSampler,input.TexCoord).rgb*0.227027;
    c+=(tex2D(SourceSampler,input.TexCoord+t*1.384615).rgb+tex2D(SourceSampler,input.TexCoord-t*1.384615).rgb)*0.316216;
    c+=(tex2D(SourceSampler,input.TexCoord+t*3.230769).rgb+tex2D(SourceSampler,input.TexCoord-t*3.230769).rgb)*0.070270;
    return float4(c,1);
}

float3 Fxaa(float2 uv)
{
    float3 m=tex2D(SourceSampler,uv).rgb;
    float3 n=tex2D(SourceSampler,uv+float2(0,-SourceTexelSize.y)).rgb;
    float3 s=tex2D(SourceSampler,uv+float2(0, SourceTexelSize.y)).rgb;
    float3 w=tex2D(SourceSampler,uv+float2(-SourceTexelSize.x,0)).rgb;
    float3 e=tex2D(SourceSampler,uv+float2( SourceTexelSize.x,0)).rgb;
    float lm=Luma(m), contrast=max(max(max(Luma(n),Luma(s)),max(Luma(w),Luma(e))),lm)-min(min(min(Luma(n),Luma(s)),min(Luma(w),Luma(e))),lm);
    return contrast < 0.055 ? m : (m*0.5+(n+s+w+e)*0.125);
}
float3 Aces(float3 x)
{
    const float a=2.51,b=0.03,c=2.43,d=0.59,e=0.14;
    return saturate((x*(a*x+b))/(x*(c*x+d)+e));
}
float4 Composite(VSOut input):COLOR0
{
    // The current forward shaders write display-space colors. Decode them
    // before exposure/ACES, then encode exactly once at the end.
    float3 scene=pow(saturate(Fxaa(input.TexCoord)),2.2);
    float3 bloom=pow(saturate(tex2D(BloomSampler,input.TexCoord).rgb),2.2);
    float3 mapped=Aces((scene+bloom*BloomStrength)*Exposure);
    return float4(pow(mapped,1.0/2.2),1);
}

// Colour grading (ColorGrading in HdrPostProcessPipeline). The C# side sends
// offsets from identity, so every step below multiplies by exactly 1 or adds
// exactly 0 for an identity grade and renders the same pixels as Composite.
float3 GradeTint = float3(1,1,1);
float2 GradeSaturationContrast;       // saturation - 1, contrast - 1
float3 GradeLift;
float3 GradeGain = float3(1,1,1);
float3 GradeGammaExponent;            // 1 / gamma - 1
float4 GradeLutParameters;            // size, 1 / width, 1 / height, strength
texture GradeLut;
sampler2D GradeLutSampler = sampler_state { Texture=<GradeLut>; MinFilter=Linear; MagFilter=Linear; MipFilter=None; AddressU=Clamp; AddressV=Clamp; };

// Grades a tone-mapped linear colour in [0, 1] and returns display colour.
float3 Grade(float3 c)
{
    c*=GradeTint;
    c=max(c+(c-Luma(c))*GradeSaturationContrast.x,0);
    c=saturate(c*GradeGain+GradeLift*(1-c));
    // c^(1/gamma) written as c * c^(1/gamma - 1): pow(x, 0) is exactly 1.
    c*=pow(max(c,0.000001),GradeGammaExponent);
    float3 display=pow(c,1.0/2.2);
    return saturate(display+(display-0.5)*GradeSaturationContrast.y);
}

float3 GradeLinear(float2 uv)
{
    float3 scene=pow(saturate(Fxaa(uv)),2.2);
    float3 bloom=pow(saturate(tex2D(BloomSampler,uv).rgb),2.2);
    float3 c=Aces((scene+bloom*BloomStrength)*Exposure);
    return Grade(c);
}

// ToneMapping.None (HdrPostProcessPipeline): the scene is already display
// colour, so there is no curve. Decode, add bloom, scale by Exposure (C# binds
// only the grade exposure, exactly 1 at 0 stops) and clamp to [0, 1]. With an
// identity grade, no bloom and FXAA off this returns the scene within 1/255.
float3 DisplayLinear(float2 uv)
{
    float3 scene=pow(saturate(Fxaa(uv)),2.2);
    float3 bloom=pow(saturate(tex2D(BloomSampler,uv).rgb),2.2);
    return saturate((scene+bloom*BloomStrength)*Exposure);
}

// Strip LUT: size*size by size texels; red across a cell, green down, blue picks the cell.
float3 SampleLut(float3 c)
{
    float size=GradeLutParameters.x;
    float blue=c.b*(size-1);
    float cell0=floor(blue);
    float cell1=min(cell0+1,size-1);
    float2 uv=float2((c.r*(size-1)+0.5)*GradeLutParameters.y,(c.g*(size-1)+0.5)*GradeLutParameters.z);
    float3 a=tex2D(GradeLutSampler,uv+float2(cell0*size*GradeLutParameters.y,0)).rgb;
    float3 b=tex2D(GradeLutSampler,uv+float2(cell1*size*GradeLutParameters.y,0)).rgb;
    return lerp(a,b,blue-cell0);
}

float4 CompositeGradedPS(VSOut input):COLOR0
{
    return float4(GradeLinear(input.TexCoord),1);
}

float4 CompositeGradedLutPS(VSOut input):COLOR0
{
    float3 display=GradeLinear(input.TexCoord);
    return float4(lerp(display,SampleLut(display),GradeLutParameters.w),1);
}

float4 CompositeDisplayPS(VSOut input):COLOR0
{
    return float4(pow(DisplayLinear(input.TexCoord),1.0/2.2),1);
}

float4 CompositeDisplayGradedPS(VSOut input):COLOR0
{
    return float4(Grade(DisplayLinear(input.TexCoord)),1);
}

float4 CompositeDisplayGradedLutPS(VSOut input):COLOR0
{
    float3 display=Grade(DisplayLinear(input.TexCoord));
    return float4(lerp(display,SampleLut(display),GradeLutParameters.w),1);
}

technique ExtractBloom { pass P0 { VertexShader=compile VS_SHADERMODEL VSMain(); PixelShader=compile PS_SHADERMODEL Extract(); } }
technique BlurH { pass P0 { VertexShader=compile VS_SHADERMODEL VSMain(); PixelShader=compile PS_SHADERMODEL BlurHorizontal(); } }
technique BlurV { pass P0 { VertexShader=compile VS_SHADERMODEL VSMain(); PixelShader=compile PS_SHADERMODEL BlurVertical(); } }
technique CompositeFinal { pass P0 { VertexShader=compile VS_SHADERMODEL VSMain(); PixelShader=compile PS_SHADERMODEL Composite(); } }
technique CompositeGraded { pass P0 { VertexShader=compile VS_SHADERMODEL VSMain(); PixelShader=compile PS_GRADED_SHADERMODEL CompositeGradedPS(); } }
technique CompositeGradedLut { pass P0 { VertexShader=compile VS_SHADERMODEL VSMain(); PixelShader=compile PS_GRADED_SHADERMODEL CompositeGradedLutPS(); } }
technique CompositeDisplay { pass P0 { VertexShader=compile VS_SHADERMODEL VSMain(); PixelShader=compile PS_SHADERMODEL CompositeDisplayPS(); } }
technique CompositeDisplayGraded { pass P0 { VertexShader=compile VS_SHADERMODEL VSMain(); PixelShader=compile PS_GRADED_SHADERMODEL CompositeDisplayGradedPS(); } }
technique CompositeDisplayGradedLut { pass P0 { VertexShader=compile VS_SHADERMODEL VSMain(); PixelShader=compile PS_GRADED_SHADERMODEL CompositeDisplayGradedLutPS(); } }
