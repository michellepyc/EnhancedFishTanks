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
    float4 _SurfacePoint;       // xyz: a point on the mean surface plane
    float4 _SurfaceNormal;      // xyz: unit plane normal, pointing out of the liquid
    float4x4 _WorldToContainer; // world -> container space (rotation and translation only)
    float4 _BoxHalfExtents;     // xyz: inner half size (m); w: 1 once the renderer has set the per-frame values
    float4 _SurfaceSlopes;      // x, y: mean surface slopes along the container's X and Z axes (dimensionless)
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

// Height of the curved first-mode surface above the mean plane at this point (m).
// A rectangular tank's first sloshing mode has the shape η ∝ sin(πx/L) (Dodge 2000), not a straight line; with the
// amplitude chosen to meet the walls at the plane's heights, the offset from the plane along each axis is
//   δ(x) = s·(h·sin(πx/(2h)) − x),   h = half length
// It is zero at the centre and the walls, adds no volume, and outside the container (x clamped) it is zero, so the
// surface there is the plane. Mirrors SloshMath.FirstModeOffset.
float SurfaceOffset(float3 positionWS)
{
    float2 halfLength = max(_BoxHalfExtents.xz, 1e-4);
    float2 q = clamp(ToContainerPoint(positionWS).xz, -halfLength, halfLength);
    float2 offset = _SurfaceSlopes.xy * (halfLength * sin(0.5 * PI * q / halfLength) - q);
    return offset.x + offset.y;
}

// Signed height of a point above the liquid's free surface (m): positive in the air, negative in the liquid.
// Measured along the mean normal from the mean plane, minus the curved first-mode offset.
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

// Normal of the curved free surface at a point on it (world space, unit length).
// Tilting the mean normal by the offset's gradient: n' = normalize(n − x̂·∂δ/∂x − ẑ·∂δ/∂z), with
// ∂δ/∂x = s·((π/2)·cos(πx/(2h)) − 1), and x̂, ẑ the container's axes in world space (rows of the world-to-container
// rotation).
float3 SurfaceNormalAt(float3 positionWS)
{
    float2 halfLength = max(_BoxHalfExtents.xz, 1e-4);
    float2 q = clamp(ToContainerPoint(positionWS).xz, -halfLength, halfLength);
    float2 gradient = _SurfaceSlopes.xy * (0.5 * PI * cos(0.5 * PI * q / halfLength) - 1.0);
    float3 axisXWS = _WorldToContainer[0].xyz;
    float3 axisZWS = _WorldToContainer[2].xyz;
    return normalize(_SurfaceNormal.xyz - axisXWS * gradient.x - axisZWS * gradient.y);
}

// Distance along a ray to the curved free surface, starting from a first guess t (normally the hit with the mean
// plane). Fixed-point (Newton-like) refinement: t ← t − f(t) / (d · n), where f is HeightAboveSurface along the ray
// and d · n its slope ignoring the small curvature term. The offset is small and smooth, so a few steps converge
// for all but grazing rays, where the plane hit is already a close answer.
float RefineSurfaceHit(float3 originWS, float3 directionWS, float t)
{
    float rate = dot(directionWS, _SurfaceNormal.xyz);
    if (abs(rate) < 1e-4)
    {
        return t;
    }

    [unroll]
    for (int i = 0; i < 4; i++)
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
