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
            // like Arabic), the mesh emits one strip sampling BOTH glyph
            // tiles. Merging must happen in COVERAGE space as a clamped sum:
            // at an exact ink abutment both SDFs read 0.5, so max(dA,dB)
            // leaves a 50%-alpha ridge, and sequential alpha blending leaves
            // 75%. Abutting AA coverages are complementary (0.5 + 0.5 = 1),
            // so saturate(aA + aB) closes the joint exactly. Regular quads
            // set bWeight = 0 so their single sample isn't double-counted.
            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float4 uvA : TEXCOORD0; // xy = tile uv A, z = layer A, w = A's valid v-min
                float4 uvB : TEXCOORD1; // xy = tile uv B, z = layer B, w = B's valid v-min
                float4 valid : TEXCOORD2; // x = A's valid v-max, y = B's v-max, z = B weight
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                float4 uvA : TEXCOORD0;
                float4 uvB : TEXCOORD1;
                float3 valid : TEXCOORD2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uvA = v.uvA;
                o.uvB = v.uvB;
                o.valid = v.valid.xyz;
                return o;
            }

            float Coverage(float3 uvLayer)
            {
                float d = UNITY_SAMPLE_TEX2DARRAY(_GlyphTex, uvLayer).r;
                float w = max(fwidth(d), 1e-4);
                return smoothstep(0.5 - w, 0.5 + w, d);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Clamping v to the tile's own range keeps extrapolated strip
                // uvs from reading neighboring tiles; the padding ring the
                // clamp lands on is guaranteed "far outside" (0).
                float aA = Coverage(float3(i.uvA.x, clamp(i.uvA.y, i.uvA.w, i.valid.x), i.uvA.z));
                float aB = Coverage(float3(i.uvB.x, clamp(i.uvB.y, i.uvB.w, i.valid.y), i.uvB.z));
                fixed4 c = i.color;
                c.a *= saturate(aA + i.valid.z * aB);
                return c;
            }
            ENDCG
        }
    }
}
