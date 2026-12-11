// Light through and off the liquid: Beer–Lambert absorption, fresnel and reflections, shadows, lighting, and refraction
// of the background.
// Part of LiquidCommon.hlsl (include that file, not this one): uses its CBUFFER and helpers.

#ifndef ENHANCED_FISHTANKS_LIQUID_OPTICS_INCLUDED
#define ENHANCED_FISHTANKS_LIQUID_OPTICS_INCLUDED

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

#endif // ENHANCED_FISHTANKS_LIQUID_OPTICS_INCLUDED
