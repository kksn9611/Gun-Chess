// Used by BoardLookRenderer. Pass 0 mutes the map, pass 1 draws the outline around CharacterToon units.
Shader "Hidden/GunChess/BoardLook"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        ENDHLSL

        Pass // draws the map again on top of itself with softer colors
        {
            Name "MapColor"
            ZWrite Off
            ZTest Equal
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            TEXTURE2D(_LookSource);
            float4 _LookMap; // color to remove, darkening

            float4 Vert(float3 positionOS : POSITION) : SV_POSITION { return TransformObjectToHClip(positionOS); }

            half4 Frag(float4 positionCS : SV_POSITION) : SV_Target
            {
                float3 c = LOAD_TEXTURE2D(_LookSource, uint2(positionCS.xy)).rgb;
                float high = max(c.r, max(c.g, c.b));
                float saturation = (high - min(c.r, min(c.g, c.b))) / max(high, 1e-4);
                float3 gray = dot(c, float3(0.2126, 0.7152, 0.0722));
                float mute = _LookMap.x * saturate(saturation * 1.5); // strong colors lose more, gray stays
                c = lerp(c, gray, mute) * (1 - 0.6 * mute); // less glow too, or orange light turns pink
                return half4(c * (1 - _LookMap.y), 1);
            }
            ENDHLSL
        }
        Pass // darkens pixels next to a unit part that is closer to the camera
        {
            Name "Outline"
            ZWrite On
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            TEXTURE2D(_LookMask); // device depth of the units, 0 where there is none
            float4 _LookOutline;  // width in pixels, depth step that counts as an inner line (0 = silhouette only)

            float4 Vert(uint id : SV_VertexID) : SV_POSITION { return GetFullScreenTriangleVertexPosition(id); }

            half4 Frag(float4 positionCS : SV_POSITION, out float depth : SV_Depth) : SV_Target
            {
                int2 center = int2(positionCS.xy);
                float own = LOAD_TEXTURE2D(_LookMask, center).r;
                float limit = own > 0 ? LinearEyeDepth(own, _ZBufferParams) - _LookOutline.y : 1e9;
                float width = _LookOutline.x, alpha = 0, near = 1e9;
                if (own > 0 && _LookOutline.y <= 0) discard;

                for (int ring = 1; ring <= (int)ceil(width); ring++)
                    for (int k = 0; k < 16; k++)
                    {
                        float angle = k * (TWO_PI / 16);
                        float mask = LOAD_TEXTURE2D(_LookMask, center + int2(round(ring * float2(cos(angle), sin(angle))))).r;
                        if (mask <= 0) continue;
                        float eye = LinearEyeDepth(mask, _ZBufferParams);
                        if (eye >= limit) continue;
                        alpha = max(alpha, saturate(width - ring + 1));
                        near = min(near, eye);
                    }
                clip(alpha - 0.02);
                near -= 0.08; // the ground right under a shoe is slightly closer than the shoe
                depth = (1 / near - _ZBufferParams.w) / _ZBufferParams.z;
                return half4(0.002, 0.002, 0.003, alpha);
            }
            ENDHLSL
        }
    }
}
