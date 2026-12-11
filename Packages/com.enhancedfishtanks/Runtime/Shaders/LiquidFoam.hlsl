// Foam: drifting value noise, the band and rafts on the surface, and the meniscus line seen through the glass.
// Part of LiquidCommon.hlsl (include that file, not this one): uses its CBUFFER and helpers.

#ifndef ENHANCED_FISHTANKS_LIQUID_FOAM_INCLUDED
#define ENHANCED_FISHTANKS_LIQUID_FOAM_INCLUDED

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

// Foam colour lit by the main light (foam is a rough, bright diffuser).
half3 LitFoamColor(float3 normalWS)
{
    Light mainLight = GetMainLight();
    half lambert = saturate(dot(normalWS, mainLight.direction));
    return _FoamColor.rgb * lerp(half3(1.0, 1.0, 1.0), mainLight.color, 0.5) * (0.7 + 0.3 * lambert);
}

#endif // ENHANCED_FISHTANKS_LIQUID_FOAM_INCLUDED
