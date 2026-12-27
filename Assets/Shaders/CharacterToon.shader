// Matches the toon preview material of the Blender character file (Modules.blend).
// Tint mask: R = area tinted by _BaseColor, G = right iris, B = left iris.
// Face texture: 8 expressions along U, eye shape rows along V.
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
        float _Expression;
        float _EyeRow;
        CBUFFER_END

        float4 _LookShade; // from BoardLookRenderer: brightness added at the feet (x) and the head (y), 0 when off

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_TintMask);

        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 normalWS : TEXCOORD1; float height : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };

        Varyings Vert(Attributes i)
        {
            Varyings o;
            UNITY_SETUP_INSTANCE_ID(i);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.positionCS = TransformObjectToHClip(i.positionOS.xyz);
            o.normalWS = TransformObjectToWorldNormal(i.normalOS);
            // skinned parts share the pelvis as origin, so the shading follows the body in any pose
            o.height = 0.536 + (TransformObjectToWorld(i.positionOS.xyz).y - UNITY_MATRIX_M._m13) / 2.4;
            o.uv = TRANSFORM_TEX(i.uv, _BaseMap) + float2(_Expression, _EyeRow) * 0.124; // cell size in the face texture
            return o;
        }

        half4 Frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
        {
            half3 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb;
            half3 m = SAMPLE_TEXTURE2D(_TintMask, sampler_BaseMap, i.uv).rgb;
            c *= lerp(1, _BaseColor.rgb, m.r) * lerp(1, _EyeRight.rgb, m.g) * lerp(1, _EyeLeft.rgb, m.b);
            float3 n = normalize(i.normalWS) * (front ? 1 : -1);
            half lit = step(0.08, dot(n, GetMainLight().direction));
            c *= 1 + lerp(_LookShade.x, _LookShade.y, smoothstep(0, 0.75, i.height));
            return half4(c * lerp(_ShadowColor.rgb, 1, lit), 1);
        }

        half4 FragDepth(Varyings i) : SV_Target { return i.positionCS.z; }
        float4 FragMask(Varyings i) : SV_Target { return i.positionCS.z; }
        half4 FragNormals(Varyings i, bool front : SV_IsFrontFace) : SV_Target { return half4(normalize(i.normalWS) * (front ? 1 : -1), 0); }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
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
