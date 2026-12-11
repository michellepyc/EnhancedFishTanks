// The sloshing surface: box cosine modes, cylinder Bessel modes, cosmetic ripples, the surface normal and ray hits on
// the curved surface. Mirrors LiquidSlosh.SurfaceHeightOffset.
// Part of LiquidCommon.hlsl (include that file, not this one): uses its CBUFFER and helpers.

#ifndef ENHANCED_FISHTANKS_LIQUID_WAVES_INCLUDED
#define ENHANCED_FISHTANKS_LIQUID_WAVES_INCLUDED

// Bessel function J₁(x): the rational and asymptotic approximations of Numerical Recipes (bessj1), the same formula
// as CylinderModes.BesselJ1. Large constants are fine in single precision: only their ratio matters.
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

// Bessel function J₀(x): Numerical Recipes (bessj0), the same formula as CylinderModes.BesselJ0. Both branches are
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

// Axisymmetric cylinder modes J₀(λₙr/R)/J₀(λₙ), λₙ the zeros of J₁ (see CylinderModes.AxisymmetricRoot).
static const float2 LiquidAxisymmetricRoots = float2(3.8317, 7.0156);
static const float2 LiquidAxisymmetricWallValues = float2(-0.402759, 0.300116);

// Roots ξₙ of J₁′ and the wall values J₁(ξₙ) of the four cylinder modes (see CylinderModes.Root).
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

#endif // ENHANCED_FISHTANKS_LIQUID_WAVES_INCLUDED
