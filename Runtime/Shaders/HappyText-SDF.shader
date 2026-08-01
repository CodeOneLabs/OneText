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
        // The canvas system drives this global: overlay canvases get Always,
        // world-space canvases get LEqual so text can be occluded correctly.
        // Code that renders a canvas by hand (editor/headless capture) must set
        // it itself — see HappyTextProofScene.
        ZTest [unity_GUIZTestMode]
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

            // Sweep-line slices: the mesh cuts each text line at every glyph
            // quad boundary, and each slice samples EVERY glyph covering it
            // (up to three: e.g. base + mark + neighbor). Coverages are
            // antialiased per glyph and merged as a clamped sum — abutting
            // AA coverages are complementary (0.5 + 0.5 = 1), so joints of
            // connected scripts close exactly, and no pixel is ever drawn
            // twice regardless of overlap topology. An unused sample slot is
            // marked by a negative layer index.
            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float4 uvA : TEXCOORD0; // xy = tile uv, z = layer (<0 = unused), w = tile v-min
                float4 uvB : TEXCOORD1;
                float4 uvC : TEXCOORD3;
                float4 vmax : TEXCOORD2; // xyz = tile v-max for A/B/C
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                float4 uvA : TEXCOORD0;
                float4 uvB : TEXCOORD1;
                float4 uvC : TEXCOORD3;
                float3 vmax : TEXCOORD2;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uvA = v.uvA;
                o.uvB = v.uvB;
                o.uvC = v.uvC;
                o.vmax = v.vmax.xyz;
                return o;
            }

            float Coverage(float4 uv, float vmax)
            {
                // Clamping v into the tile keeps extrapolated slice uvs from
                // reading neighboring tiles; the padding ring the clamp lands
                // on is guaranteed "far outside" (0).
                float3 s = float3(uv.x, clamp(uv.y, uv.w, vmax), abs(uv.z));
                float d = UNITY_SAMPLE_TEX2DARRAY(_GlyphTex, s).r;
                float w = max(fwidth(d), 1e-4);
                return step(0, uv.z) * smoothstep(0.5 - w, 0.5 + w, d);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float a = Coverage(i.uvA, i.vmax.x)
                        + Coverage(i.uvB, i.vmax.y)
                        + Coverage(i.uvC, i.vmax.z);
                fixed4 c = i.color;
                c.a *= saturate(a);
                return c;
            }
            ENDCG
        }
    }
}
