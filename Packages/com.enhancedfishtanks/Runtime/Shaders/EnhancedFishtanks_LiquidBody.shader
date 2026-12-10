// Liquid body: the water seen through the container walls.
// Draws the FRONT faces of the closed liquid mesh, discards everything above the mean surface plane, and makes each
// fragment as opaque as the liquid the view ray crosses behind it (Beer–Lambert). Shared math: LiquidCommon.hlsl.
Shader "EnhancedFishtanks/LiquidBody"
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
            "Queue" = "Transparent-1"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "LiquidBody"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex LiquidVertex
            #pragma fragment BodyFragment

            #include "Packages/com.enhancedfishtanks/Runtime/Shaders/LiquidCommon.hlsl"

            half4 BodyFragment(LiquidVaryings input) : SV_Target
            {
                if (!LiquidIsConfigured())
                {
                    discard;
                }

                float3 fragmentWS = input.positionWS;

                // 1. Nothing is drawn above the surface: there is no liquid there.
                clip(-HeightAboveSurface(fragmentWS));

                float3 cameraWS = GetCameraPositionWS();
                float3 toFragment = fragmentWS - cameraWS;
                float fragmentDistance = length(toFragment);
                float3 rayWS = toFragment / max(fragmentDistance, 1e-6);
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                float3 normalWS = normalize(input.normalWS);
                // Foam just below the surface on this wall (the meniscus line and any foam head), before any jump to
                // the underside of floating liquid.
                half wallFoam = WallFoam(fragmentWS) * _FoamColor.a;

                // 2. Liquid floating off the floor: a wall point below its underside is in the air gap. The ray may
                //    still enter the liquid through the underside further on; start there, lit as a downward face.
                if (LiquidIsFloating())
                {
                    float gapDepth = -HeightAboveBottom(fragmentWS);
                    if (gapDepth > 0.0)
                    {
                        if (rayWS.y <= 1e-5)
                        {
                            discard; // the ray never rises to the liquid
                        }

                        float entryDistance = gapDepth / rayWS.y;
                        fragmentWS += rayWS * entryDistance;
                        fragmentDistance += entryDistance;
                        if (!ContainerContains(ToContainerPoint(fragmentWS)) || HeightAboveSurface(fragmentWS) > 0.0)
                        {
                            discard; // it leaves the container, or passes above the liquid, first
                        }

                        normalWS = float3(0.0, -1.0, 0.0);
                        wallFoam = 0.0;
                    }
                }

                // 3. Length of liquid behind this point along the view ray: the shortest of
                //    - the distance to the far wall (the ray leaves the container),
                //    - the distance to the nearest opaque object (fish, decorations, the room behind),
                //    - the distance up to the surface, if the ray rises through it,
                //    - the distance down to the underside of floating liquid, if the ray descends through it.
                float thickness = ContainerExitDistance(ToContainerPoint(fragmentWS), ToContainerDirection(rayWS));
                thickness = min(thickness, SceneDistanceAlongRay(screenUV, rayWS) - fragmentDistance);
                thickness = min(thickness, DistanceToSurfaceFromBelow(fragmentWS, rayWS));
                thickness = min(thickness, DistanceToBottomFromAbove(fragmentWS, rayWS));

                // 4. Beer–Lambert opacity, lit colour and a fresnel rim towards the surface tint.
                half4 absorption = LiquidAbsorption(thickness);
                half alpha = absorption.a * _WaterColor.a;
                half fresnel = FresnelWeight(normalWS, -rayWS);
                half3 color = lerp(LitWaterColor(normalWS) * absorption.rgb, _SurfaceColor.rgb, 0.5 * fresnel);

                // 5. The meniscus line and foam head at the top of the wall.
                color = lerp(color, LitFoamColor(normalWS), wallFoam);
                alpha = max(alpha, wallFoam);
                // 6. Premultiplied, with the opaque background behind bent by refraction.
                return LiquidComposite(color, saturate(alpha), screenUV, normalWS, fragmentDistance, rayWS);
            }
            ENDHLSL
        }

        // Shadow of the liquid: only its shadow-map pass. There is deliberately no DepthOnly/DepthNormals pass: the
        // liquid must stay out of the camera depth texture, which the forward passes read for the scene behind it
        // (and SSAO reads for opaque contact shadows).
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex LiquidShadowVertex
            #pragma fragment LiquidShadowFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.enhancedfishtanks/Runtime/Shaders/LiquidCommon.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"

            // Set by URP for the light whose shadow map is being drawn.
            float3 _LightDirection;
            float3 _LightPosition;

            struct LiquidShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            LiquidShadowVaryings LiquidShadowVertex(LiquidAttributes input)
            {
                LiquidShadowVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
            #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
            #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                output.positionCS = positionCS;
                output.positionWS = positionWS;
                return output;
            }

            half4 LiquidShadowFragment(LiquidShadowVaryings input) : SV_Target
            {
                if (!LiquidIsConfigured())
                {
                    discard;
                }

                // Only the part of the container holding liquid casts a shadow (not the air above it or the gap
                // under floating liquid).
                clip(-HeightAboveSurface(input.positionWS));
                if (LiquidIsFloating())
                {
                    clip(HeightAboveBottom(input.positionWS));
                }

                // Screen-door transparency: a texel casts shadow with probability equal to the liquid's opacity;
                // soft-shadow filtering blends the pattern into a lighter shadow for clear liquids.
                clip(LiquidShadowDensity() - InterleavedGradientNoise(input.positionCS.xy, 0));
                return 0;
            }
            ENDHLSL
        }
    }

    FallBack Off
}
