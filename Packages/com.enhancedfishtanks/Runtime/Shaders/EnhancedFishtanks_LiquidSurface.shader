// Liquid surface: the free surface seen from above.
// Draws the BACK faces of the closed liquid mesh. For each, it intersects the camera ray with the mean surface plane
// and shades the hit point X only if X lies inside the container, so the surface never shows through the side walls
// (the classic artifact of the plain back-face trick). X's depth is written so opaque objects sort against the real
// surface. Shared math: LiquidCommon.hlsl.
Shader "EnhancedFishtanks/LiquidSurface"
{
    Properties
    {
        _WaterColor ("Water Color", Color) = (0.16, 0.48, 0.52, 0.92)
        _SurfaceColor ("Surface Color", Color) = (0.75, 0.92, 0.95, 0.55)
        _Absorption ("Absorption (1/m)", Range(0, 20)) = 1.5
        _FresnelPower ("Fresnel Power", Range(0.5, 8)) = 4
        [HideInInspector] _SurfacePoint ("Surface Point", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SurfaceNormal ("Surface Normal", Vector) = (0, 1, 0, 0)
        [HideInInspector] _BoxHalfExtents ("Box Half Extents", Vector) = (0.5, 0.3, 0.25, 0)
        [HideInInspector] _ModesX ("Slosh Modes X", Vector) = (0, 0, 0, 0)
        [HideInInspector] _ModesZ ("Slosh Modes Z", Vector) = (0, 0, 0, 0)
        [HideInInspector] _EvenModes ("Slosh Even Modes", Vector) = (0, 0, 0, 0)
        [HideInInspector] _LiquidBottom ("Liquid Bottom", Vector) = (0, 0, 0, 0)
        [HideInInspector] _Ripple ("Ripples", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SurfaceFrame ("Surface Frame", Vector) = (1, 0, 0.5, 0.5)
        [HideInInspector] _SurfaceCentre ("Surface Centre", Vector) = (0, 0, 0, 0)
        [HideInInspector] _FoamParams ("Foam Parameters", Vector) = (0, 0, 0, 0)
        [HideInInspector] _AbsorptionTint ("Absorption Tint", Vector) = (1, 1, 1, 0)
        [HideInInspector] _FoamColor ("Foam Colour", Color) = (0.95, 0.98, 1, 0.85)
        [HideInInspector] _LatheProfile0 ("Lathe Profile 0", Vector) = (0, 0, 0, 0)
        [HideInInspector] _LatheProfile1 ("Lathe Profile 1", Vector) = (0, 0, 0, 0)
        [HideInInspector] _LatheProfile2 ("Lathe Profile 2", Vector) = (0, 0, 0, 0)
        [HideInInspector] _LatheProfile3 ("Lathe Profile 3", Vector) = (0, 0, 0, 0)
        [HideInInspector] _LatheHeight ("Lathe Height", Float) = 0
        [HideInInspector] _ContainerType ("Container Type", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent-2"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "LiquidSurface"
            Tags { "LightMode" = "UniversalForward" }

            Cull Front
            ZWrite Off
            ZTest LEqual
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex LiquidVertex
            #pragma fragment SurfaceFragment

            #include "Packages/com.enhancedfishtanks/Runtime/Shaders/LiquidCommon.hlsl"

            half4 SurfaceFragment(LiquidVaryings input, out float outputDepth : SV_Depth) : SV_Target
            {
                outputDepth = input.positionCS.z;
                if (!LiquidIsConfigured())
                {
                    discard;
                }

                float3 cameraWS = GetCameraPositionWS();
                float3 normalWS = _SurfaceNormal.xyz;

                // 1. From on or below the plane the surface is not visible from above; the body pass covers
                //    underwater views.
                float cameraHeight = HeightAboveSurface(cameraWS);
                if (cameraHeight <= 0.0)
                {
                    discard;
                }

                // 2. Ray C -> B (back-face fragment) against the surface: first the mean plane,
                //    t = −height(C) / (r · n), then refined onto the sloshing (modal) surface.
                //    The hit must lie between the camera and the back face.
                float3 toBackFace = input.positionWS - cameraWS;
                float backFaceDistance = length(toBackFace);
                float3 rayWS = toBackFace / max(backFaceDistance, 1e-6);
                float rate = dot(rayWS, normalWS);
                if (rate >= -1e-6)
                {
                    discard; // parallel to the plane or moving away from it
                }

                float t = RefineSurfaceHit(cameraWS, rayWS, -cameraHeight / rate);
                if (t <= 0.0 || t >= backFaceDistance)
                {
                    discard;
                }

                // 3. The hit must be inside the container; otherwise this ray crosses the plane outside the glass and
                //    the "surface" would appear through a side wall.
                float3 hitWS = cameraWS + rayWS * t;
                if (!ContainerContains(ToContainerPoint(hitWS)))
                {
                    discard;
                }

                // 4. Depth of the real surface point, so opaque objects above the water hide it correctly.
                float4 hitCS = TransformWorldToHClip(hitWS);
                outputDepth = hitCS.z / hitCS.w;

                // 5. Liquid below the surface along the ray, until the back face (where the ray leaves the convex
                //    container), the nearest opaque object, or the underside of floating liquid, whichever comes
                //    first.
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                float thickness = min(backFaceDistance, SceneDistanceAlongRay(screenUV, rayWS)) - t;
                thickness = min(thickness, DistanceToBottomFromAbove(hitWS, rayWS));
                half4 absorption = LiquidAbsorption(thickness);
                half bodyAlpha = absorption.a * _WaterColor.a;

                // Surface tint grows towards grazing angles (fresnel); a Blinn-Phong highlight from the main light
                // makes the surface readable. Both use the curved surface's own normal, so the highlight slides
                // across the water as it sloshes.
                normalWS = SurfaceNormalAt(hitWS);
                float3 viewWS = -rayWS;
                half fresnel = FresnelWeight(normalWS, viewWS);
                half surfaceMix = saturate(_SurfaceColor.a * (0.35 + 0.65 * fresnel));
                Light mainLight = GetMainLight();
                float3 halfVector = normalize(mainLight.direction + viewWS);
                half highlight = (half)(pow(saturate(dot(normalWS, halfVector)), 200.0) * 0.8);

                half3 color = lerp(LitWaterColor(normalWS) * absorption.rgb, _SurfaceColor.rgb, surfaceMix) +
                              highlight * mainLight.color;
                half alpha = saturate(max(bodyAlpha, surfaceMix) + highlight);

                // 6. The surroundings mirrored in the surface (the reflection probe), weighted by water's fresnel.
                half reflectance = SurfaceReflectance(normalWS, viewWS);
                color = lerp(color, SurfaceEnvironmentReflection(normalWS, viewWS, hitWS), reflectance);
                alpha = max(alpha, reflectance);

                // 7. Foam floating on the surface: a band at the walls and, when heavy, patches (a soda's head).
                half foam = FoamCoverage(ToContainerPoint(hitWS)) * _FoamColor.a;
                color = lerp(color, LitFoamColor(normalWS), foam);
                alpha = max(alpha, foam);
                // 8. Premultiplied, with what lies beneath the surface bent by it.
                return LiquidComposite(color, alpha, screenUV, normalWS, t, rayWS);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
