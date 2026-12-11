// Container shape in the liquid shaders: container space, the box or lathe inside test, how far a ray travels to the
// walls, and the underside of floating liquid.
// Part of LiquidCommon.hlsl (include that file, not this one): uses its CBUFFER and helpers.

#ifndef ENHANCED_FISHTANKS_LIQUID_CONTAINER_INCLUDED
#define ENHANCED_FISHTANKS_LIQUID_CONTAINER_INCLUDED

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

#endif // ENHANCED_FISHTANKS_LIQUID_CONTAINER_INCLUDED
