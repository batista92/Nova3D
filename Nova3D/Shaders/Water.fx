#if OPENGL
#define SV_POSITION POSITION
#define VS_SHADERMODEL vs_3_0
#define PS_SHADERMODEL ps_3_0
#else
#define VS_SHADERMODEL vs_4_0_level_9_1
// The water pixel shader exceeds the level_9_1 instruction limit (it already
// did in 0.4); full ps_4_0 like PBR.fx. DesktopGL is unaffected.
#define PS_SHADERMODEL ps_4_0
#endif

float4x4 ViewProjection;
float3 CameraPosition;
float3 LightDirection;
// Wave phase in seconds of default-speed animation. WaterMaterial integrates
// WaterAppearance.WaveSpeed over the clock on the CPU and binds the result here,
// so a speed change alters only the rate (equal to the clock at speed 1, as in 0.4).
float Time;

// WaterAppearance minus its defaults (bound by WaterMaterial). MonoGame ignores
// HLSL initialisers, so an unbound parameter is 0, which is the 0.4 look; and
// each delta adds exactly 0 (or multiplies by exactly 1) at its default, so the
// default water renders the same pixels as 0.4.
float3 ShallowColorDelta;   // ShallowColor - (.035, .31, .40)
float3 DeepColorDelta;      // DeepColor - (.018, .15, .24)
float3 SkyColorDelta;       // SkyColor - (.42, .52, .64)
float4 WaveDelta;           // amplitude - 1, frequency - 1, 0 (speed is integrated into Time), chop
float4 WaterSurface;        // rough specular exponent, rough specular intensity, rough-highlight blend, opacity - .82

// Scene fog (Nova3D.Rendering.Atmosphere.SceneFog, bound by WaterMaterial).
// FogParameters: mode (0 off, 1 linear, 2 exponential, 3 exponential squared),
// density, linear start, linear end. FogHeight: base height, height falloff,
// max opacity. Unbound (zero) means off, and mode 0 returns exactly 0. The
// fixed 1500-2900 grey fade below predates it and is kept unchanged.
float3 FogColor;
float4 FogParameters;
float3 FogHeight;

struct VI{float4 Position:POSITION0;float3 Normal:NORMAL0;float4 Color:COLOR0;};
struct VO{float4 Position:SV_POSITION;float3 WorldPosition:TEXCOORD0;float Depth:TEXCOORD1;};
VO VS(VI i){VO o;o.WorldPosition=i.Position.xyz;o.Position=mul(i.Position,ViewProjection);o.Depth=distance(CameraPosition,i.Position.xyz);return o;}

// Same expression in every Nova3D forward shader and in SceneFog.Evaluate.
// MojoShader flattens selects, so both sides of each one stay finite.
float SceneFogFactor(float3 worldPosition)
{
    float distanceToCamera=length(worldPosition-CameraPosition);
    float h0=max(CameraPosition.y-FogHeight.x,0.0);
    float h1=max(worldPosition.y-FogHeight.x,0.0);
    float e0=exp(-min(FogHeight.y*h0,80.0));
    float e1=exp(-min(FogHeight.y*h1,80.0));
    float dh=FogHeight.y*(h1-h0);
    float safeDh=abs(dh)>0.0001?dh:0.0001;
    float heightScale=abs(dh)>0.0001?(e0-e1)/safeDh:e0;
    float opticalDepth=min(FogParameters.y*distanceToCamera*heightScale,80.0);
    float linearFog=saturate((distanceToCamera-FogParameters.z)/max(FogParameters.w-FogParameters.z,0.0001))*heightScale;
    float exponentialFog=1.0-exp(-opticalDepth);
    float squaredFog=1.0-exp(-opticalDepth*opticalDepth);
    float fog=FogParameters.x<1.5?linearFog:FogParameters.x<2.5?exponentialFog:squaredFog;
    return FogParameters.x<0.5?0.0:saturate(fog)*FogHeight.z;
}

float4 PS(VO i):COLOR0
{
    float frequency=1+WaveDelta.y;
    float2 p=i.WorldPosition.xz*frequency;
    float t=Time;
    float waveX=cos(p.x*.055+t*.85)*.055+cos((p.x+p.y)*.031-t*.62)*.031;
    float waveZ=sin(p.y*.047-t*.72)*.047+cos((p.x-p.y)*.027+t*.51)*.027;
    // Chop: a short, steep octave for rough water (0 by default).
    waveX+=WaveDelta.w*cos(p.x*.21+p.y*.06+t*1.9)*.035;
    waveZ+=WaveDelta.w*sin(p.y*.19-p.x*.08-t*1.7)*.035;
    // Slope scales with amplitude and frequency (derivative of A sin(kx)).
    float slope=(1+WaveDelta.x)*frequency;
    float3 n=normalize(float3(-waveX*slope,1,-waveZ*slope));
    float3 v=normalize(CameraPosition-i.WorldPosition);
    float3 l=normalize(-LightDirection);
    float3 h=normalize(v+l);
    float fresnel=.04+.96*pow(1-saturate(dot(n,v)),5);
    float diffuse=.28+.38*max(dot(n,l),0);
    float nh=max(dot(n,h),0);
    // Default highlight keeps the 0.4 literal exponent; rough water blends to a wider lobe.
    float specular=lerp(pow(nh,96)*1.8,pow(nh,WaterSurface.x)*WaterSurface.y,WaterSurface.z);
    float ripple=.5+.5*sin(p.x*.12+p.y*.09+t*.9);
    float3 deep=float3(.018,.15,.24)+DeepColorDelta;
    float3 shallow=float3(.035,.31,.40)+ShallowColorDelta;
    float3 sky=float3(.42,.52,.64)+SkyColorDelta;
    float3 color=lerp(deep,shallow,.30+ripple*.08)*diffuse;
    color=lerp(color,sky,fresnel*.55)+specular;
    float fog=saturate((i.Depth-1500)/1400);
    color=lerp(color,float3(.38,.42,.47),fog);
    float sceneFog=SceneFogFactor(i.WorldPosition);
    color=lerp(color,FogColor,sceneFog);
    return float4(pow(saturate(color),1/2.2),lerp(.82+WaterSurface.w,1,sceneFog));
}

technique Water{pass P0{VertexShader=compile VS_SHADERMODEL VS();PixelShader=compile PS_SHADERMODEL PS();}}
