Shader "BaseUnitTest/ToonTint"
{
    Properties
    {
        _BaseMap("Base Map", 2D) = "white" {}
        _BaseColor("Tint", Color) = (1,1,1,1)
        _TintMask("Tint Mask (white = tinted)", 2D) = "white" {}
        _Expression("Expression 0-7", Float) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 2
        _ShadowColor("Shadow", Color) = (0.62,0.60,0.66,1)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Cull [_Cull]
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST; half4 _BaseColor; half4 _ShadowColor; float _Expression;
        CBUFFER_END
        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap); TEXTURE2D(_TintMask);
        struct A { float4 p:POSITION; float3 n:NORMAL; float2 uv:TEXCOORD0; };
        struct V { float4 p:SV_POSITION; float3 n:TEXCOORD1; float2 uv:TEXCOORD0; };
        V vert(A i) { V o; o.p=TransformObjectToHClip(i.p.xyz); o.n=TransformObjectToWorldNormal(i.n); o.uv=TRANSFORM_TEX(i.uv,_BaseMap)+float2(_Expression*0.124,0); return o; }
        half4 frag(V i):SV_Target
        {
            half4 c=SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv);
            half m=SAMPLE_TEXTURE2D(_TintMask,sampler_BaseMap,i.uv).r;
            c.rgb*=lerp(half3(1,1,1),_BaseColor.rgb,m);
            half l=step(0.1,dot(normalize(i.n),GetMainLight().direction));
            return half4(c.rgb*lerp(_ShadowColor.rgb,half3(1,1,1),l),1);
        }
        half4 depthFrag(V i):SV_Target { return 0; }
        ENDHLSL
        Pass { Name "Forward" Tags { "LightMode"="UniversalForward" } HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            ENDHLSL }
        Pass { Name "ShadowCaster" Tags { "LightMode"="ShadowCaster" } ColorMask 0 HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment depthFrag
            ENDHLSL }
        Pass { Name "DepthOnly" Tags { "LightMode"="DepthOnly" } ColorMask R HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment depthFrag
            ENDHLSL }
    }
}
