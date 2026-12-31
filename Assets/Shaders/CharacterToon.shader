// Matches the toon preview material of the Blender character file (Modules.blend).
// Tint mask: R = area tinted by _BaseColor, G = right iris, B = left iris.
// Face texture: 8 expressions along U, eye shape rows along V.
// Alpha of _BaseColor is the opacity. CharacterImporter sets the blend values and the queue below 1 (magic decorations).
Shader "GunChess/CharacterToon"
{
    Properties
    {
        _BaseMap("Base Map", 2D) = "white" {}
        _TintMask("Tint Mask", 2D) = "white" {}
        _BaseColor("Tint", Color) = (1,1,1,1)
        _EyeRight("Right Eye", Color) = (1,1,1,1)
        _EyeLeft("Left Eye", Color) = (1,1,1,1)
        _Expression("Expression (0-7)", Float) = 0
        _EyeRow("Eye Shape Row (-2 to 2)", Float) = 0
        _ShadowColor("Shadow", Color) = (0.81,0.80,0.83,1)
        _InsideShade("Inside Brightness (skirts)", Range(0, 1)) = 1
        _Part("Part (0 other, 1 hair, 2 face)", Float) = 0
        [HideInInspector] _SrcBlend("Source Blend", Float) = 1
        [HideInInspector] _DstBlend("Destination Blend", Float) = 0
        [HideInInspector] _Cull("Cull", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Cull Off // hair and clothes are single-layer sheets

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST;
        half4 _BaseColor;
        half4 _EyeRight;
        half4 _EyeLeft;
        half4 _ShadowColor;
        half _InsideShade; // brightness of back faces, so a leg under a lifted skirt does not look like it pierces the cloth
        float _Expression;
        float _EyeRow;
        float _Part;
        CBUFFER_END

        float4 _LookShade; // from BoardLookRenderer: brightness added at the feet (x) and the head (y), 0 when off
        float4 _LookTone; // from BoardLookRenderer: two-step shadow (x), hair shine (y), lift of dark clothes (z), 0 when off

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_TintMask);

        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 normalWS : TEXCOORD1; float height : TEXCOORD2; float3 positionWS : TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO };

        Varyings Vert(Attributes i)
        {
            Varyings o;
            UNITY_SETUP_INSTANCE_ID(i);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.positionWS = TransformObjectToWorld(i.positionOS.xyz);
            o.positionCS = TransformWorldToHClip(o.positionWS);
            o.normalWS = TransformObjectToWorldNormal(i.normalOS);
            // skinned parts share the pelvis as origin, so the shading follows the body in any pose
            o.height = 0.536 + (o.positionWS.y - UNITY_MATRIX_M._m13) / 2.4;
            o.uv = TRANSFORM_TEX(i.uv, _BaseMap) + float2(_Expression, _EyeRow) * 0.124; // cell size in the face texture
            return o;
        }

        // Two shadow steps in a cool tone, slightly brighter where the surface faces up. The face stays unshaded.
        half3 ToneShade(half3 shade, float3 n)
        {
            half light = dot(n, GetMainLight().direction);
            half3 steps = lerp(half3(0.56, 0.55, 0.70), lerp(half3(0.74, 0.74, 0.84), 1, smoothstep(0.02, 0.12, light)), smoothstep(-0.52, -0.40, light));
            if (_Part > 1.5) steps = 1;
            return lerp(shade, steps * lerp(0.94, 1.07, n.y * 0.5 + 0.5), _LookTone.x);
        }

        // Bright band around the crown, on the side that faces the camera
        half3 HairShine(half3 c, float3 n, float2 uv, float3 positionWS)
        {
            float2 toCamera = normalize((_WorldSpaceCameraPos - positionWS).xz);
            half facing = smoothstep(0.15, 0.45, dot(toCamera, n.xz / max(length(n.xz), 0.001)));
            half height = n.y + 0.035 * sin(uv.x * 160 + uv.y * 90); // uneven edge
            half band = smoothstep(0.50, 0.54, height) * (1 - smoothstep(0.68, 0.72, height));
            return band * facing * (0.06 + 0.32 * c) * _LookTone.y;
        }

        // Black clothes would sink into the dark street
        half3 DarkLift(half3 c, float3 n)
        {
            half dark = 1 - smoothstep(0.02, 0.40, max(c.r, max(c.g, c.b)));
            return dark * half3(0.75, 0.80, 1.0) * lerp(0.4, 1.25, saturate(n.y)) * _LookTone.z;
        }

        half4 Frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
        {
            half3 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb;
            half3 m = SAMPLE_TEXTURE2D(_TintMask, sampler_BaseMap, i.uv).rgb;
            c *= lerp(1, _BaseColor.rgb, m.r) * lerp(1, _EyeRight.rgb, m.g) * lerp(1, _EyeLeft.rgb, m.b);
            float3 n = normalize(i.normalWS) * (front ? 1 : -1);
            half lit = step(0.08, dot(n, GetMainLight().direction));
            c *= 1 + lerp(_LookShade.x, _LookShade.y, smoothstep(0, 0.75, i.height));
            if (!front) c *= _InsideShade;
            half3 color = c * ToneShade(lerp(_ShadowColor.rgb, 1, lit), n);
            if (_Part < 0.5) color += DarkLift(c, n);
            else if (_Part < 1.5) color += HairShine(c, n, i.uv, i.positionWS);
            return half4(color, _BaseColor.a);
        }

        half4 FragDepth(Varyings i) : SV_Target { return i.positionCS.z; }
        float4 FragMask(Varyings i) : SV_Target { return i.positionCS.z; }
        half4 FragNormals(Varyings i, bool front : SV_IsFrontFace) : SV_Target { return half4(normalize(i.normalWS) * (front ? 1 : -1), 0); }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            Blend [_SrcBlend] [_DstBlend], One OneMinusSrcAlpha
            Cull [_Cull] // see-through parts draw only their front layer
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDepth
            #pragma multi_compile_instancing
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragDepth
            #pragma multi_compile_instancing
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragNormals
            #pragma multi_compile_instancing
            ENDHLSL
        }
        Pass // drawn only by BoardLookRenderer, for the outline
        {
            Name "UnitMask"
            Tags { "LightMode"="UnitMask" }
            ZWrite Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragMask
            #pragma multi_compile_instancing
            ENDHLSL
        }
    }
}
