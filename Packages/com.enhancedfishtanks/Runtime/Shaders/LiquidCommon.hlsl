// Shared ray, volume and absorption functions for the Enhanced Fishtanks liquid shaders.
//
// The liquid is drawn from one closed container-shaped mesh by two renderers:
//   LiquidSurface (Cull Front, back faces, queue Transparent-2): intersects each view ray with the mean surface
//                 plane and shades the free surface where that hit lies inside the container.
//   LiquidBody    (Cull Back, front faces, queue Transparent-1): shades the water seen through the walls,
//                 clipped above the surface plane.
// Both use Beer–Lambert absorption over the length of liquid the view ray crosses, so opaque objects inside
// (fish) fade with depth. Everything per-material lives in one UnityPerMaterial CBUFFER without arrays, which keeps
// both shaders compatible with the SRP Batcher.
//
// Conventions: world space unless a name says otherwise; "container space" is the container's local frame without
// scale; distances in metres. Box tanks (_ContainerType 0) have their origin at the inner volume's centre; lathed
// containers (_ContainerType 1: cups, bottles) at the centre of the inner floor with the axis along +Y, liquid in
// 0 ≤ y ≤ _LatheHeight inside the revolved radius profile.

#ifndef ENHANCED_FISHTANKS_LIQUID_COMMON_INCLUDED
#define ENHANCED_FISHTANKS_LIQUID_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

CBUFFER_START(UnityPerMaterial)
    float4 _SurfacePoint;       // xyz: a point on the rest surface plane (the fill level)
    float4 _SurfaceNormal;      // xyz: unit normal of the rest plane, pointing out of the liquid (world up)
    float4x4 _WorldToContainer; // world -> container space (rotation and translation only)
    float4 _BoxHalfExtents;     // xyz: inner half size (m) (lathe: R_max, H/2, R_max); w: 1 once values are set
    float4 _ModesX;             // amplitudes (m) of the sloshing modes m = 1, 3, 5, 7 along the container's X axis
    float4 _ModesZ;             // amplitudes (m) of the sloshing modes n = 1, 3, 5, 7 along the container's Z axis
    float4 _EvenModes;          // symmetric modes (m): box (X m=2, X m=4, Z m=2, Z m=4); lathe (axisymmetric 1, 2, -, -)
    float4 _LiquidBottom;       // xyz: a point on the level underside of liquid floating off the floor; w: 1 while it floats
    float4 _Ripple;             // xyz: amplitudes (m) of the three cosmetic ripples; w: ripple clock (s)
    float4 _SurfaceFrame;       // free surface frame: xy = horizontal slosh axis X (world x, z); zw = half-widths along X and Z (m)
    float4 _SurfaceCentre;      // xy: world x, z of the surface centre; z: surface radius of a lathed container (m)
    float4 _FoamParams;         // x: foam amount 0-1; y: foam band width at the walls (m); z: head/meniscus thickness (m); w: clock (s)
    half4 _WaterColor;          // rgb: body colour; a: maximum opacity
    half4 _SurfaceColor;        // rgb: surface tint; a: strength of the surface tint
    half4 _FoamColor;           // rgb: foam colour; a: foam opacity
    float _Absorption;          // σ, absorption coefficient (1/m)
    float4 _AbsorptionTint;     // rgb: per-channel multipliers of σ; a: how much thick paths darken (0 = not at all)
    float _FresnelPower;        // exponent of the Schlick-style fresnel term
    float4 _LatheProfile0;      // lathe inner radii (m) at 16 equally spaced heights, floor to top: samples 0-3
    float4 _LatheProfile1;      // samples 4-7
    float4 _LatheProfile2;      // samples 8-11
    float4 _LatheProfile3;      // samples 12-15
    float _LatheHeight;         // lathe inner height H (m)
    float _ContainerType;       // 0 = box, 1 = lathe (a uniform branch: one draw never mixes the two)
CBUFFER_END

// Stand-in for "no intersection" in min() chains: far beyond any tank.
#define LIQUID_NO_HIT 1.0e6

struct LiquidAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    UNITY_VERTEX_INPUT_INSTANCE_ID
};

struct LiquidVaryings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float3 normalWS : TEXCOORD1;
    UNITY_VERTEX_OUTPUT_STEREO
};

LiquidVaryings LiquidVertex(LiquidAttributes input)
{
    LiquidVaryings output;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
    output.positionCS = positions.positionCS;
    output.positionWS = positions.positionWS;
    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
    return output;
}

// True once LiquidRenderer has pushed this frame's container and surface. Until then (e.g. in Edit mode, where the
// renderer does not run) nothing is drawn rather than drawing with meaningless defaults.
bool LiquidIsConfigured()
{
    return _BoxHalfExtents.w > 0.5;
}

// The rest, by topic. Order matters: waves use the container helpers, foam and optics use both.
#include "Packages/com.enhancedfishtanks/Runtime/Shaders/LiquidContainer.hlsl"
#include "Packages/com.enhancedfishtanks/Runtime/Shaders/LiquidWaves.hlsl"
#include "Packages/com.enhancedfishtanks/Runtime/Shaders/LiquidFoam.hlsl"
#include "Packages/com.enhancedfishtanks/Runtime/Shaders/LiquidOptics.hlsl"

#endif // ENHANCED_FISHTANKS_LIQUID_COMMON_INCLUDED
