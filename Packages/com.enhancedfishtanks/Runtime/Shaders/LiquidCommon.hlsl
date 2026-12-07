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
// Conventions: world space unless a name says otherwise; "container space" is the tank's local frame without scale
// (origin at the inner volume's centre); distances in metres.

#ifndef ENHANCED_FISHTANKS_LIQUID_COMMON_INCLUDED
#define ENHANCED_FISHTANKS_LIQUID_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

CBUFFER_START(UnityPerMaterial)
    float4 _SurfacePoint;       // xyz: a point on the rest surface plane (the fill level)
    float4 _SurfaceNormal;      // xyz: unit normal of the rest plane, pointing out of the liquid (world up)
    float4x4 _WorldToContainer; // world -> container space (rotation and translation only)
    float4 _BoxHalfExtents;     // xyz: inner half size (m); w: 1 once the renderer has set the per-frame values
    float4 _ModesX;             // amplitudes (m) of the sloshing modes m = 1, 3, 5, 7 along the container's X axis
    float4 _ModesZ;             // amplitudes (m) of the sloshing modes n = 1, 3, 5, 7 along the container's Z axis
    half4 _WaterColor;          // rgb: body colour; a: maximum opacity
    half4 _SurfaceColor;        // rgb: surface tint; a: strength of the surface tint
    float _Absorption;          // σ, absorption coefficient (1/m)
    float _FresnelPower;        // exponent of the Schlick-style fresnel term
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

float3 ToContainerPoint(float3 positionWS)
{
    return mul(_WorldToContainer, float4(positionWS, 1.0)).xyz;
}

float3 ToContainerDirection(float3 directionWS)
{
    // No scale in _WorldToContainer, so directions keep unit length.
    return mul((float3x3)_WorldToContainer, directionWS);
}

// Mode numbers of the four simulated modes per axis (only odd modes respond to horizontal shaking).
static const float4 LiquidModeNumbers = float4(1.0, 3.0, 5.0, 7.0);

// Phases mπ(x + L/2)/L of the four modes along one axis, with x clamped to the container (L = 2·halfLength).
float4 ModePhases(float coordinate, float halfLength)
{
    float q = clamp(coordinate, -halfLength, halfLength);
    return LiquidModeNumbers * PI * (q + halfLength) / (2.0 * halfLength);
}

// Height of the sloshing surface above the rest plane at this point (m): a sum of linear tank modes,
//   η = Σ βₘ·cos(mπ(x + L/2)/L) + Σ βₙ·cos(nπ(z + W/2)/W)
// (Faltinsen & Timokha 2009). Each mode integrates to zero over the tank, so the surface holds the same volume.
// Mirrors LiquidSlosh.SurfaceHeightOffset.
float SurfaceOffset(float3 positionWS)
{
    float2 halfLength = max(_BoxHalfExtents.xz, 1e-4);
    float3 pointCS = ToContainerPoint(positionWS);
    return dot(_ModesX, cos(ModePhases(pointCS.x, halfLength.x))) +
           dot(_ModesZ, cos(ModePhases(pointCS.z, halfLength.y)));
}

// Signed height of a point above the liquid's free surface (m): positive in the air, negative in the liquid.
// Measured along the rest-plane normal, minus the modal surface height.
float HeightAboveSurface(float3 positionWS)
{
    return dot(positionWS - _SurfacePoint.xyz, _SurfaceNormal.xyz) - SurfaceOffset(positionWS);
}

// Distance along a ray from a point inside an axis-aligned box (container space) to where it leaves the box.
// Slab method (Kay & Kajiya 1986): per axis the ray is inside between t = (−h − o)/d and (h − o)/d; it leaves at the
// smallest of the per-axis far values.
float BoxExitDistance(float3 originCS, float3 directionCS, float3 halfExtents)
{
    // Nudge zero components so 1/d stays finite; an axis-parallel ray then exits "very far" on that axis.
    float3 safeDirection = directionCS + (abs(directionCS) < 1e-6) * 1e-6;
    float3 inverseDirection = 1.0 / safeDirection;
    float3 t0 = (-halfExtents - originCS) * inverseDirection;
    float3 t1 = (halfExtents - originCS) * inverseDirection;
    float3 tFar = max(t0, t1);
    return max(0.0, min(min(tFar.x, tFar.y), tFar.z));
}

// True when a container-space point lies inside the box (with a small tolerance for points on the walls).
bool BoxContains(float3 pointCS, float3 halfExtents)
{
    return all(abs(pointCS) <= halfExtents + 1e-4);
}

// Normal of the sloshing surface at a point on it (world space, unit length).
// Tilting the rest normal by the surface gradient: n' = normalize(n − x̂·∂η/∂x − ẑ·∂η/∂z), with
// ∂η/∂x = −Σ βₘ·(mπ/L)·sin(mπ(x + L/2)/L), and x̂, ẑ the container's axes in world space (rows of the
// world-to-container rotation).
float3 SurfaceNormalAt(float3 positionWS)
{
    float2 halfLength = max(_BoxHalfExtents.xz, 1e-4);
    float3 pointCS = ToContainerPoint(positionWS);
    float2 gradient;
    gradient.x = -dot(_ModesX, LiquidModeNumbers * PI / (2.0 * halfLength.x) * sin(ModePhases(pointCS.x, halfLength.x)));
    gradient.y = -dot(_ModesZ, LiquidModeNumbers * PI / (2.0 * halfLength.y) * sin(ModePhases(pointCS.z, halfLength.y)));
    float3 axisXWS = _WorldToContainer[0].xyz;
    float3 axisZWS = _WorldToContainer[2].xyz;
    return normalize(_SurfaceNormal.xyz - axisXWS * gradient.x - axisZWS * gradient.y);
}

// Distance along a ray to the sloshing surface, starting from a first guess t (normally the hit with the rest
// plane). Fixed-point (Newton-like) refinement: t ← t − f(t) / (d · n), where f is HeightAboveSurface along the ray
// and d · n its slope ignoring the surface's own gradient. The surface is gently sloped (soft-limited to the max
// tilt), so a few steps converge for all but grazing rays, where the plane hit is already a close answer.
float RefineSurfaceHit(float3 originWS, float3 directionWS, float t)
{
    float rate = dot(directionWS, _SurfaceNormal.xyz);
    if (abs(rate) < 1e-4)
    {
        return t;
    }

    [unroll]
    for (int i = 0; i < 6; i++)
    {
        t -= HeightAboveSurface(originWS + directionWS * t) / rate;
    }

    return t;
}

// Distance along a ray from a point in the liquid to the surface, if the ray heads up through it.
// Mean-plane intersection t = −height / (d · n), refined onto the curved surface; valid when the ray moves towards
// the surface from below.
float DistanceToSurfaceFromBelow(float3 originWS, float3 directionWS)
{
    float rate = dot(directionWS, _SurfaceNormal.xyz);
    float height = HeightAboveSurface(originWS);
    if (rate <= 1e-5 || height > 0.0)
    {
        return LIQUID_NO_HIT;
    }

    return max(0.0, RefineSurfaceHit(originWS, directionWS, -height / rate));
}

// Distance from the camera, along the unit view ray through this pixel, to the nearest opaque surface.
// The depth texture stores eye-space depth (distance along the camera's forward axis); dividing by the cosine
// between the ray and the forward axis converts it to distance along the ray. Perspective cameras only.
float SceneDistanceAlongRay(float2 screenUV, float3 rayDirectionWS)
{
    float sceneEyeDepth = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
    float3 cameraForwardWS = -UNITY_MATRIX_V[2].xyz;
    float cosine = max(dot(rayDirectionWS, cameraForwardWS), 1e-4);
    return sceneEyeDepth / cosine;
}

// Beer–Lambert law: the fraction of light absorbed over a path of length d through a medium with absorption
// coefficient σ is 1 − exp(−σ d). Used directly as the liquid's opacity (single channel).
half LiquidOpacity(float thickness)
{
    return (half)(1.0 - exp(-_Absorption * max(thickness, 0.0)));
}

// Schlick-style fresnel weight: 0 looking straight at a surface, rising to 1 at grazing angles.
half FresnelWeight(float3 normalWS, float3 viewDirectionWS)
{
    return (half)pow(1.0 - saturate(dot(normalWS, viewDirectionWS)), _FresnelPower);
}

// Water body colour with a subtle main-light N·L term so the volume reads as three-dimensional.
half3 LitWaterColor(float3 normalWS)
{
    Light mainLight = GetMainLight();
    half lambert = saturate(dot(normalWS, mainLight.direction));
    half3 lightTint = lerp(half3(1.0, 1.0, 1.0), mainLight.color, 0.5);
    return _WaterColor.rgb * lightTint * (0.75 + 0.25 * lambert);
}

#endif // ENHANCED_FISHTANKS_LIQUID_COMMON_INCLUDED
