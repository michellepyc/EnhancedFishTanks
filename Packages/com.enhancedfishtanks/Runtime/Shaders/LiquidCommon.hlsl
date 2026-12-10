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

// True while the liquid floats off the container floor (thrown up when the container is pulled down faster than
// gravity). Its underside is then the level plane through _LiquidBottom; otherwise the floor bounds it.
bool LiquidIsFloating()
{
    return _LiquidBottom.w > 0.5;
}

// Height (m) of a world point above the floating liquid's level underside: positive inside the liquid.
float HeightAboveBottom(float3 positionWS)
{
    return positionWS.y - _LiquidBottom.y;
}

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

bool IsLathe()
{
    return _ContainerType > 0.5;
}

// Radius sample i (0..15) of the lathe profile, unpacked from the four float4 properties.
float LatheProfileSample(int i)
{
    float4 block = i < 4 ? _LatheProfile0 : (i < 8 ? _LatheProfile1 : (i < 12 ? _LatheProfile2 : _LatheProfile3));
    return block[i & 3];
}

// Lathe inner radius at height y (m), linearly interpolated between samples (mirrors LatheMath.RadiusAt).
float LatheRadiusAt(float y)
{
    float t = saturate(y / max(_LatheHeight, 1e-4)) * 15.0;
    int i = min((int)floor(t), 14);
    return lerp(LatheProfileSample(i), LatheProfileSample(i + 1), t - i);
}

// Bessel function J₁(x): the rational and asymptotic approximations of Numerical Recipes (bessj1), the same formula
// as SloshMath.BesselJ1. Large constants are fine in single precision: only their ratio matters.
float BesselJ1(float x)
{
    float ax = abs(x);

    // |x| < 8: rational approximation.
    float y = x * x;
    float a1 = x * (72362614232.0 + y * (-7895059235.0 + y * (242396853.1 + y * (-2972611.439 +
               y * (15704.48260 + y * -30.16036606)))));
    float a2 = 144725228442.0 + y * (2300535178.0 + y * (18583304.74 + y * (99447.43394 +
               y * (376.9991397 + y))));
    float small = a1 / a2;

    // |x| ≥ 8: asymptotic form (evaluated with a safe argument; only selected when |x| ≥ 8).
    float axSafe = max(ax, 8.0);
    float z = 8.0 / axSafe;
    float zz = z * z;
    float xx = axSafe - 2.356194491;
    float p = 1.0 + zz * (0.183105e-2 + zz * (-0.3516396496e-4 + zz * (0.2457520174e-5 + zz * -0.240337019e-6)));
    float q = 0.04687499995 + zz * (-0.2002690873e-3 + zz * (0.8449199096e-5 + zz * (-0.88228987e-6 +
              zz * 0.105787412e-6)));
    float large = sqrt(0.636619772 / axSafe) * (cos(xx) * p - z * sin(xx) * q);
    large = x < 0.0 ? -large : large;

    return ax < 8.0 ? small : large;
}

// Bessel function J₀(x): Numerical Recipes (bessj0), the same formula as SloshMath.BesselJ0. Both branches are
// evaluated (with a safe argument) and selected, so the compiler sees no early return.
float BesselJ0(float x)
{
    float ax = abs(x);
    float y = x * x;
    float a1 = 57568490574.0 + y * (-13362590354.0 + y * (651619640.7 + y * (-11214424.18 +
               y * (77392.33017 + y * -184.9052456))));
    float a2 = 57568490411.0 + y * (1029532985.0 + y * (9494680.718 + y * (59272.64853 +
               y * (267.8532712 + y))));
    float small = a1 / a2;

    float axSafe = max(ax, 8.0);
    float z = 8.0 / axSafe;
    float zz = z * z;
    float xx = axSafe - 0.785398164;
    float p = 1.0 + zz * (-0.1098628627e-2 + zz * (0.2734510407e-4 + zz * (-0.2073370639e-5 + zz * 0.2093887211e-6)));
    float q = -0.1562499995e-1 + zz * (0.1430488765e-3 + zz * (-0.6911147651e-5 + zz * (0.7621095161e-6 -
              zz * 0.934935152e-7)));
    float large = sqrt(0.636619772 / axSafe) * (cos(xx) * p - z * sin(xx) * q);
    return ax < 8.0 ? small : large;
}

// Axisymmetric cylinder modes J₀(λₙr/R)/J₀(λₙ), λₙ the zeros of J₁ (see SloshMath.CylinderAxisymmetricRoot).
static const float2 LiquidAxisymmetricRoots = float2(3.8317, 7.0156);
static const float2 LiquidAxisymmetricWallValues = float2(-0.402759, 0.300116);

// Roots ξₙ of J₁′ and the wall values J₁(ξₙ) of the four cylinder modes (see SloshMath.CylinderModeRoot).
static const float4 LiquidCylinderRoots = float4(1.8412, 5.3314, 8.5363, 11.7060);
static const float4 LiquidCylinderWallValues = float4(0.581865, -0.346126, 0.273300, -0.233304);

// Coordinates (s, t) of a world point in the free surface's own frame: along the two horizontal slosh axes,
// measured from the surface centre (LiquidSlosh.SurfaceFrame / SurfaceCentre). Axis Z is axis X turned 90° about up.
float2 SurfaceFrameCoordinates(float3 positionWS)
{
    float2 offset = positionWS.xz - _SurfaceCentre.xy;
    float2 axisX = _SurfaceFrame.xy;
    float2 axisZ = float2(-axisX.y, axisX.x);
    return float2(dot(offset, axisX), dot(offset, axisZ));
}

// Surface height of the cylinder modes at a container point (lathe frame, axis at x = z = 0):
//   η = Σ βₙ·J₁(ξₙr/R)/J₁(ξₙ)·x/r + Σ βₙ'·J₁(ξₙr/R)/J₁(ξₙ)·z/r   (Dodge 2000), r clamped to R.
float LatheSurfaceOffset(float2 st)
{
    // The level ellipse of a tilted lathe is mapped onto a circle of the surface radius (upright: identity).
    float radius = max(_SurfaceCentre.z, 1e-4);
    float2 q = st * radius / max(_SurfaceFrame.zw, 1e-4);
    // On the axis the shapes are zero (J₁(0) = 0); a tiny floor on r avoids dividing by zero there.
    float r = max(length(q), 1e-6);
    float clampedR = min(r, radius);
    float4 kr = LiquidCylinderRoots * (clampedR / radius);
    float4 shape = float4(BesselJ1(kr.x), BesselJ1(kr.y), BesselJ1(kr.z), BesselJ1(kr.w)) / LiquidCylinderWallValues;
    float2 lr = LiquidAxisymmetricRoots * (clampedR / radius);
    float2 axisymmetric = float2(BesselJ0(lr.x), BesselJ0(lr.y)) / LiquidAxisymmetricWallValues;
    return (dot(_ModesX, shape) * q.x + dot(_ModesZ, shape) * q.y) / r + dot(_EvenModes.xy, axisymmetric);
}

// Mode numbers of the four simulated modes per axis (only odd modes respond to horizontal shaking).
static const float4 LiquidModeNumbers = float4(1.0, 3.0, 5.0, 7.0);

// Mode numbers of the two symmetric box modes per axis (driven only by vertical shaking).
static const float2 LiquidEvenModeNumbers = float2(2.0, 4.0);

// Phases mπ(x + L/2)/L of the four modes along one axis, with x clamped to the container (L = 2·halfLength).
float4 ModePhases(float coordinate, float halfLength)
{
    float q = clamp(coordinate, -halfLength, halfLength);
    return LiquidModeNumbers * PI * (q + halfLength) / (2.0 * halfLength);
}

// Cosmetic ripples (mirrors LiquidEffectsMath): three short capillary-gravity waves, wavelengths 2.6, 1.7, 1.1 cm,
// travelling in fixed directions in the container's XZ plane so they move with the container. Frequencies from
// ω² = g·k + (γ/ρ)·k³ for water. Amplitudes (kept at a·k ≤ 0.04 each) come from LiquidRenderer in _Ripple.xyz.
static const float3 LiquidRippleWavenumbers = float3(241.66, 369.60, 571.20);
static const float3 LiquidRippleFrequencies = float3(58.32, 85.51, 138.59);
static const float2 LiquidRippleDirection0 = float2(0.8000, 0.6000);
static const float2 LiquidRippleDirection1 = float2(-0.6428, 0.7660);
static const float2 LiquidRippleDirection2 = float2(-0.2588, -0.9659);

// Phases k·(d·x) − ω·t of the three ripples at a container-space point.
float3 RipplePhases(float3 pointCS)
{
    float3 along = float3(dot(pointCS.xz, LiquidRippleDirection0), dot(pointCS.xz, LiquidRippleDirection1),
                          dot(pointCS.xz, LiquidRippleDirection2));
    return LiquidRippleWavenumbers * along - LiquidRippleFrequencies * _Ripple.w;
}

// Ripple height (m) at a container-space point: Σ aᵢ·sin(phaseᵢ).
float RippleOffset(float3 pointCS)
{
    return dot(_Ripple.xyz, sin(RipplePhases(pointCS)));
}

// Gradient of RippleOffset in the container's XZ plane: Σ aᵢ·kᵢ·cos(phaseᵢ)·dᵢ.
float2 RippleGradient(float3 pointCS)
{
    float3 slope = _Ripple.xyz * LiquidRippleWavenumbers * cos(RipplePhases(pointCS));
    return slope.x * LiquidRippleDirection0 + slope.y * LiquidRippleDirection1 + slope.z * LiquidRippleDirection2;
}

// Height of the sloshing surface above the rest plane at this point (m): a sum of linear tank modes,
//   η = Σ βₘ·cos(mπ(x + L/2)/L) + Σ βₙ·cos(nπ(z + W/2)/W)
// (Faltinsen & Timokha 2009). Each mode integrates to zero over the tank, so the surface holds the same volume.
// Mirrors LiquidSlosh.SurfaceHeightOffset, plus the cosmetic ripples (which the C# side leaves out).
float SurfaceOffset(float3 positionWS)
{
    float2 st = SurfaceFrameCoordinates(positionWS);
    float offset;
    if (IsLathe())
    {
        offset = LatheSurfaceOffset(st);
    }
    else
    {
        float2 halfLength = max(_SurfaceFrame.zw, 1e-4);
        float2 q = clamp(st, -halfLength, halfLength);
        float2 evenPhaseX = LiquidEvenModeNumbers * PI * (q.x + halfLength.x) / (2.0 * halfLength.x);
        float2 evenPhaseZ = LiquidEvenModeNumbers * PI * (q.y + halfLength.y) / (2.0 * halfLength.y);
        offset = dot(_ModesX, cos(ModePhases(st.x, halfLength.x))) +
                 dot(_ModesZ, cos(ModePhases(st.y, halfLength.y))) +
                 dot(_EvenModes.xy, cos(evenPhaseX)) + dot(_EvenModes.zw, cos(evenPhaseZ));
    }

    return offset + RippleOffset(ToContainerPoint(positionWS));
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

// True when a container-space point lies inside the container: the box, or (lathe) within the floor-to-top range
// and inside the profile radius at its height. The lathe test is what keeps the surface out of a bottle's neck
// walls and shoulder.
bool ContainerContains(float3 pointCS)
{
    bool inside;
    if (IsLathe())
    {
        inside = pointCS.y >= -1e-4 && pointCS.y <= _LatheHeight + 1e-4 &&
                 length(pointCS.xz) <= LatheRadiusAt(pointCS.y) + 1e-4;
    }
    else
    {
        inside = BoxContains(pointCS, _BoxHalfExtents.xyz);
    }

    return inside;
}

// Distance along a ray from a point inside the container to where it leaves it. Box: slab method. Lathe: the
// bounding cylinder (radius R_max) intersected with the floor/top slab — an over-estimate on a bottle's shoulder,
// which only makes that region look slightly denser.
float ContainerExitDistance(float3 originCS, float3 directionCS)
{
    if (!IsLathe())
    {
        return BoxExitDistance(originCS, directionCS, _BoxHalfExtents.xyz);
    }

    // Cylinder |o.xz + t·d.xz|² = R²: the larger root of a t² + 2b t + c = 0.
    float radius = _BoxHalfExtents.x;
    float a = dot(directionCS.xz, directionCS.xz);
    float b = dot(originCS.xz, directionCS.xz);
    float c = dot(originCS.xz, originCS.xz) - radius * radius;
    float cylinderExit = a > 1e-8 ? (-b + sqrt(max(b * b - a * c, 0.0))) / a : LIQUID_NO_HIT;
    float slabExit = directionCS.y > 1e-6 ? (_LatheHeight - originCS.y) / directionCS.y
                   : (directionCS.y < -1e-6 ? -originCS.y / directionCS.y : LIQUID_NO_HIT);
    return max(0.0, min(cylinderExit, slabExit));
}

// Normal of the sloshing surface at a point on it (world space, unit length).
// Tilting the rest normal by the surface gradient: n' = normalize(n − x̂·∂η/∂x − ẑ·∂η/∂z), with
// ∂η/∂x = −Σ βₘ·(mπ/L)·sin(mπ(x + L/2)/L), and x̂, ẑ the container's axes in world space (rows of the
// world-to-container rotation).
float3 SurfaceNormalAt(float3 positionWS)
{
    float2 st = SurfaceFrameCoordinates(positionWS);
    float2 gradient;
    if (IsLathe())
    {
        // Central differences over ±1 mm: the Bessel shapes have no cheap closed-form gradient here.
        const float delta = 0.001;
        gradient.x = (LatheSurfaceOffset(st + float2(delta, 0.0)) - LatheSurfaceOffset(st - float2(delta, 0.0))) /
                     (2.0 * delta);
        gradient.y = (LatheSurfaceOffset(st + float2(0.0, delta)) - LatheSurfaceOffset(st - float2(0.0, delta))) /
                     (2.0 * delta);
    }
    else
    {
        float2 halfLength = max(_SurfaceFrame.zw, 1e-4);
        float2 q = clamp(st, -halfLength, halfLength);
        float2 evenKX = LiquidEvenModeNumbers * PI / (2.0 * halfLength.x);
        float2 evenKZ = LiquidEvenModeNumbers * PI / (2.0 * halfLength.y);
        gradient.x = -dot(_ModesX, LiquidModeNumbers * PI / (2.0 * halfLength.x) * sin(ModePhases(st.x, halfLength.x)))
                     - dot(_EvenModes.xy, evenKX * sin(evenKX * (q.x + halfLength.x)));
        gradient.y = -dot(_ModesZ, LiquidModeNumbers * PI / (2.0 * halfLength.y) * sin(ModePhases(st.y, halfLength.y)))
                     - dot(_EvenModes.zw, evenKZ * sin(evenKZ * (q.y + halfLength.y)));
    }

    // Slosh slopes along the horizontal surface axes; the cosmetic ripples' slopes along the container's own axes.
    float3 axisXWS = float3(_SurfaceFrame.x, 0.0, _SurfaceFrame.y);
    float3 axisZWS = float3(-_SurfaceFrame.y, 0.0, _SurfaceFrame.x);
    float2 ripple = RippleGradient(ToContainerPoint(positionWS));
    return normalize(_SurfaceNormal.xyz - axisXWS * gradient.x - axisZWS * gradient.y -
                     _WorldToContainer[0].xyz * ripple.x - _WorldToContainer[2].xyz * ripple.y);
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

// Horizontal distance (m) from a container-space point to the nearest side wall: positive inside.
// Box: min(hₓ − |x|, h_z − |z|); lathe: R(y) − r.
float HorizontalWallDistance(float3 pointCS)
{
    float distance;
    if (IsLathe())
    {
        distance = LatheRadiusAt(pointCS.y) - length(pointCS.xz);
    }
    else
    {
        distance = min(_BoxHalfExtents.x - abs(pointCS.x), _BoxHalfExtents.z - abs(pointCS.z));
    }

    return distance;
}

// Hash of a 2D lattice point to [0, 1) (a common sine-fract hash; ample for cosmetic noise).
float LiquidHash(float2 cell)
{
    return frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
}

// Smooth value noise in [0, 1): hashed lattice values blended with a smoothstep curve.
float LiquidValueNoise(float2 p)
{
    float2 cell = floor(p);
    float2 f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    float a = LiquidHash(cell);
    float b = LiquidHash(cell + float2(1.0, 0.0));
    float c = LiquidHash(cell + float2(0.0, 1.0));
    float d = LiquidHash(cell + float2(1.0, 1.0));
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// Two octaves of drifting noise for foam, about 4 mm cells, slowly moving with the foam clock. The second octave is
// rotated (by about 37°) so the two lattices do not line up into square blobs.
float FoamNoise(float2 p)
{
    float2 drift = _FoamParams.w * float2(0.011, 0.007);
    float2 q = (p + drift) * 240.0;
    float2 rotated = float2(0.8 * q.x - 0.6 * q.y, 0.6 * q.x + 0.8 * q.y);
    return 0.6 * LiquidValueNoise(q) + 0.4 * LiquidValueNoise(rotated * 2.3 + 17.0);
}

// Foam coverage (0-1) on the free surface at a container-space point: a band along the walls whose width grows
// with the foam amount, broken up by noise, plus patches gathered into drifting rafts over the open surface once the
// amount is high (a soda's head, or water whipped up by hard shaking).
half FoamCoverage(float3 pointCS)
{
    float amount = saturate(_FoamParams.x);
    float noise = FoamNoise(pointCS.xz);
    float band = 1.0 - smoothstep(0.0, max(_FoamParams.y, 1e-4), HorizontalWallDistance(pointCS));
    float bandFoam = band * saturate(0.35 + noise);
    float patchThreshold = 1.0 - 0.55 * amount;
    float patches = smoothstep(patchThreshold, patchThreshold + 0.15, noise) * saturate(2.0 * amount - 0.4);
    // Gather the patches into rafts a few centimetres across (low-frequency mask), so heavy foam clusters and drifts
    // instead of covering a big tank evenly; more foam lets the rafts grow and merge.
    float rafts = LiquidValueNoise((pointCS.xz + _FoamParams.w * float2(0.004, -0.003)) * 14.0 + 5.0);
    patches *= smoothstep(0.55 - 0.35 * amount, 0.8 - 0.35 * amount, rafts);
    return (half)(saturate(max(bandFoam, patches)) * saturate(3.0 * amount + 0.15));
}

// Foam seen through the glass just below the surface (0-1) at a world point on the liquid's wall: a thin bright
// meniscus line that thickens into a foam head with the foam amount. Noisy along the wall.
half WallFoam(float3 positionWS)
{
    float depth = -HeightAboveSurface(positionWS);
    float thickness = max(_FoamParams.z, 1e-4);
    float3 pointCS = ToContainerPoint(positionWS);
    float noise = FoamNoise(pointCS.xz + pointCS.y);
    float band = 1.0 - smoothstep(0.5 * thickness, thickness * (1.0 + 0.6 * noise), depth);
    return (half)(band * (depth >= 0.0 ? 1.0 : 0.0) * saturate(0.45 + 0.55 * saturate(2.0 * _FoamParams.x + 0.2)));
}

// Schlick's fresnel reflectance of water (F0 ≈ 0.02): about 2 % looking straight down, approaching a mirror at
// grazing angles.
half SurfaceReflectance(float3 normalWS, float3 viewWS)
{
    float grazing = 1.0 - saturate(dot(normalWS, viewWS));
    return (half)(0.02 + 0.98 * grazing * grazing * grazing * grazing * grazing);
}

// What the free surface mirrors: the reflection probe around the container (or the sky), sampled along the
// reflected view ray. Water is almost perfectly smooth, so a low roughness.
half3 SurfaceEnvironmentReflection(float3 normalWS, float3 viewWS, float3 positionWS)
{
    return GlossyEnvironmentReflection(reflect(-viewWS, normalWS), positionWS, (half)0.05, (half)1.0);
}

// How strongly the liquid shadows light that crosses it (0-1): its opacity across the container's mean horizontal
// width W, 1 − mean(exp(−σ·tint·W)), times the maximum opacity. Water casts a faint shadow, cola a dark one.
half LiquidShadowDensity()
{
    float width = _BoxHalfExtents.x + _BoxHalfExtents.z;
    float3 transmitted = exp(-_Absorption * _AbsorptionTint.rgb * width);
    return (half)((1.0 - (transmitted.r + transmitted.g + transmitted.b) / 3.0) * _WaterColor.a);
}

// Foam colour lit by the main light (foam is a rough, bright diffuser).
half3 LitFoamColor(float3 normalWS)
{
    Light mainLight = GetMainLight();
    half lambert = saturate(dot(normalWS, mainLight.direction));
    return _FoamColor.rgb * lerp(half3(1.0, 1.0, 1.0), mainLight.color, 0.5) * (0.7 + 0.3 * lambert);
}

// Distance along a downward ray from a point in the floating liquid to its underside, or LIQUID_NO_HIT if the
// liquid rests on the floor or the ray does not descend.
float DistanceToBottomFromAbove(float3 originWS, float3 directionWS)
{
    float distance = LIQUID_NO_HIT;
    if (LiquidIsFloating() && directionWS.y < -1e-5)
    {
        distance = max(0.0, HeightAboveBottom(originWS) / -directionWS.y);
    }

    return distance;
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
// Beer–Lambert absorption per colour channel over a path of length d: transmittance T = exp(−σ·tint·d).
// Returns rgb: the factor applied to the liquid colour, a: the opacity (mean of 1 − T).
// The factor is the hue that survives the path (T over its brightest channel), so thin layers take the
// least-absorbed colour (cola: red at the edges), darkened towards the brightest transmittance by
// _AbsorptionTint.a (cola: a near-black core). With tint (1, 1, 1) and no darkening this is plain single-channel
// absorption: factor 1, opacity 1 − exp(−σ·d).
half4 LiquidAbsorption(float thickness)
{
    float3 transmitted = exp(-_Absorption * _AbsorptionTint.rgb * max(thickness, 0.0));
    float brightest = max(max(transmitted.r, transmitted.g), transmitted.b);
    float3 hue = transmitted / max(brightest, 1e-4);
    float brightness = lerp(1.0, brightest, saturate(_AbsorptionTint.a));
    float opacity = 1.0 - (transmitted.r + transmitted.g + transmitted.b) / 3.0;
    return half4(hue * brightness, opacity);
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

// Screen-space shift of the background per unit of view-space normal: about the bending water (n ≈ 1.33) gives
// through a few centimetres, tuned by eye. Curved walls act as lenses; a sloshing surface wobbles what is beneath.
#define LIQUID_REFRACTION_STRENGTH 0.035

// Final premultiplied colour of a liquid fragment with colour c and opacity a, with the opaque background seen
// through it bent by refraction. The straight background is already in the colour buffer (the blend keeps
// dst·(1 − a)); this adds the difference between the bent and the straight background (both from the camera's
// opaque texture), weighted by the light the liquid lets through. Transparent objects behind the liquid stay
// visible, only the opaque scene bends. Where the bent sample lands on something in front of the liquid, the
// straight background is kept (no "ghosts" of foreground objects).
half4 LiquidComposite(half3 color, half alpha, float2 screenUV, float3 normalWS, float fragmentDistance,
                      float3 rayWS)
{
    float3 normalVS = mul((float3x3)UNITY_MATRIX_V, normalWS);
    float2 bentUV = saturate(screenUV + normalVS.xy * LIQUID_REFRACTION_STRENGTH);
    if (SceneDistanceAlongRay(bentUV, rayWS) < fragmentDistance)
    {
        bentUV = screenUV;
    }

    half3 bent = (half3)SampleSceneColor(bentUV);
    half3 straight = (half3)SampleSceneColor(screenUV);
    half3 premultiplied = color * alpha + (bent - straight) * (1.0h - alpha);
    return half4(max(premultiplied, 0.0h), alpha);
}

#endif // ENHANCED_FISHTANKS_LIQUID_COMMON_INCLUDED
