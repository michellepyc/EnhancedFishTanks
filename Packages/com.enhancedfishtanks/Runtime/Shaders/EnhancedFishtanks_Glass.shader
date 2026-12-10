// Container glass: almost invisible looking straight through, more opaque and reflective towards grazing angles,
// as real glass is. Premultiplied blending so reflections add light without hiding what is behind; drawn after the
// liquid (queue Transparent+10). SRP Batcher compatible (all per-material values in UnityPerMaterial).
// The liquid writes no depth, so glass behind or under it would be drawn on top of it: LiquidRenderer gives each
// container its own glass instance with the container frame and liquid line, and inward-facing glass below that
// line is veiled by the liquid's opacity (cola hides the far wall, water barely changes it).
Shader "EnhancedFishtanks/Glass"
{
    Properties
    {
        _EdgeTint ("Edge Tint", Color) = (0.78, 0.9, 0.88, 1)
        _FaceOpacity ("Opacity Looking Through", Range(0, 0.3)) = 0.025
        _EdgeOpacity ("Opacity at Grazing Angles", Range(0, 1)) = 0.5
        _Smoothness ("Smoothness", Range(0, 1)) = 0.95
        _SpecularStrength ("Sun Highlight Strength", Range(0, 4)) = 1.5
        [HideInInspector] _ContainerCentre ("Container Centre", Vector) = (0, 0, 0, 0)
        [HideInInspector] _LiquidVeil ("Liquid Veil", Vector) = (0, 0, 0, 0)
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent+10"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "Glass"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex GlassVertex
            #pragma fragment GlassFragment

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _EdgeTint;
                half _FaceOpacity;
                half _EdgeOpacity;
                half _Smoothness;
                half _SpecularStrength;
                float4x4 _WorldToContainer; // world -> container space (rotation and translation), set by LiquidRenderer
                float4 _ContainerCentre;    // xyz: container-space centre of the inner volume; w: 1 once set
                float4 _LiquidVeil;         // x: world height of the liquid's rest surface; y: liquid opacity across the container
            CBUFFER_END

            // How much of this glass fragment the liquid hides (0-1): glass facing into the container (its inner
            // walls and floor) below the liquid line is seen through the liquid, so it is veiled by the liquid's
            // opacity. Glass without a liquid renderer (w = 0) is never veiled.
            half LiquidVeil(float3 positionWS, float3 normalWS)
            {
                float3 pointCS = mul(_WorldToContainer, float4(positionWS, 1.0)).xyz;
                float3 normalCS = mul((float3x3)_WorldToContainer, normalWS);
                bool inward = dot(normalCS, pointCS - _ContainerCentre.xyz) < 0.0;
                bool submerged = positionWS.y < _LiquidVeil.x;
                return (half)((_ContainerCentre.w > 0.5 && inward && submerged) ? saturate(_LiquidVeil.y) : 0.0);
            }

            struct GlassAttributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct GlassVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            GlassVaryings GlassVertex(GlassAttributes input)
            {
                GlassVaryings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                VertexPositionInputs positions = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 GlassFragment(GlassVaryings input) : SV_Target
            {
                float3 normalWS = normalize(input.normalWS);
                float3 viewWS = normalize(GetCameraPositionWS() - input.positionWS);
                float facing = saturate(dot(normalWS, viewWS));
                float grazing = 1.0 - facing;

                // Schlick's fresnel for glass (F0 ≈ 0.04): the share of light reflected rather than transmitted.
                half fresnel = (half)(0.04 + 0.96 * grazing * grazing * grazing * grazing * grazing);

                // Seen edge-on the light crosses more glass, so the glass shows more of its own (slightly green) tint.
                half opacity = (half)lerp(_FaceOpacity, _EdgeOpacity, grazing * grazing * grazing);

                half perceptualRoughness = 1.0h - _Smoothness;
                half3 reflection = GlossyEnvironmentReflection(reflect(-viewWS, normalWS), input.positionWS,
                    perceptualRoughness, 1.0h);

                Light mainLight = GetMainLight();
                float3 halfVector = normalize(mainLight.direction + viewWS);
                half specularPower = exp2(10.0h * _Smoothness + 1.0h);
                half highlight = (half)(pow(saturate(dot(normalWS, halfVector)), specularPower) * _SpecularStrength);
                half lambert = saturate(dot(normalWS, mainLight.direction));
                half3 body = _EdgeTint.rgb * lerp(half3(1.0h, 1.0h, 1.0h), mainLight.color, 0.5h) * (0.6h + 0.4h * lambert);

                // Premultiplied: the tinted body (scaled by its opacity), plus reflections and the sun highlight added
                // on top. Transmission is reduced by both the body opacity and the reflected share.
                half3 color = body * opacity + reflection * fresnel + highlight * mainLight.color;
                half alpha = saturate(opacity + fresnel);

                // Glass seen through the liquid fades by the liquid's opacity.
                half visible = 1.0h - LiquidVeil(input.positionWS, normalWS);
                return half4(color * visible, alpha * visible);
            }
            ENDHLSL
        }
    }

    FallBack Off
}
