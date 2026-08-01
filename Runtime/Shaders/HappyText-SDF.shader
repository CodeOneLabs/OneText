// Minimal SDF text shader for uGUI: samples the R8 glyph atlas
// (Texture2DArray, layer in uv.z) and does screen-space antialiased
// coverage from the 0.5 isoline. Stencil block keeps RectMask/Mask working.
Shader "HappyText/SDF"
{
    Properties
    {
        _GlyphTex ("Glyph Atlas", 2DArray) = "" {}

        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        // Overlay-style ZTest for now. [unity_GUIZTestMode] is only set up by
        // the runtime canvas system and breaks headless/editor camera renders.
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #include "UnityCG.cginc"

            UNITY_DECLARE_TEX2DARRAY(_GlyphTex);

            // Joint strips: where two glyph quads overlap (connected scripts
            // like Arabic), the mesh emits one strip that samples BOTH glyph
            // tiles and merges at the distance level (max) before a single
            // antialiasing step. Blending two half-covered edges would leave
            // a seam (1-(1-0.5)^2 = 0.75 coverage); max-of-distances doesn't.
            // Regular quads carry identical A/B data, so one shader serves both.
            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float4 uvA : TEXCOORD0; // xy = tile uv A, z = layer A, w = A's valid v-min
                float4 uvB : TEXCOORD1; // xy = tile uv B, z = layer B, w = B's valid v-min
                float4 valid : TEXCOORD2; // x = A's valid v-max, y = B's valid v-max
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                float4 uvA : TEXCOORD0;
                float4 uvB : TEXCOORD1;
                float2 vmax : TEXCOORD2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uvA = v.uvA;
                o.uvB = v.uvB;
                o.vmax = v.valid.xy;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Outside a tile's own v-range the extrapolated uv would read
                // a neighboring tile; gate that contribution to zero instead.
                float inA = step(i.uvA.w, i.uvA.y) * step(i.uvA.y, i.vmax.x);
                float inB = step(i.uvB.w, i.uvB.y) * step(i.uvB.y, i.vmax.y);
                float dA = UNITY_SAMPLE_TEX2DARRAY(_GlyphTex, i.uvA.xyz).r * inA;
                float dB = UNITY_SAMPLE_TEX2DARRAY(_GlyphTex, i.uvB.xyz).r * inB;
                float d = max(dA, dB);

                float w = max(fwidth(d), 1e-4);
                float coverage = smoothstep(0.5 - w, 0.5 + w, d);
                fixed4 c = i.color;
                c.a *= coverage;
                return c;
            }
            ENDCG
        }
    }
}
