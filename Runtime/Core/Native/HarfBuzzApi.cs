using System;
using System.Runtime.InteropServices;

namespace HappyText.Native
{
    /// <summary>
    /// Raw P/Invoke surface of libHarfBuzzSharp (plain HarfBuzz C API).
    /// Keep this file mechanical: one extern per hb_* entry point, no logic.
    /// </summary>
    internal static class HarfBuzzApi
    {
#if UNITY_IOS && !UNITY_EDITOR
        // `__Internal` would be the answer if iOS linked HarfBuzz statically
        // into the player, and that is what this used to say — but the binary
        // vendored for iOS is a dynamic *framework*, because the NuGet family
        // the other platforms come from ships no static build. A dynamic
        // library is resolved by name, and the name is the framework's binary.
        // Getting this wrong still compiles; it fails at the first shaping
        // call, on device only.
        private const string Lib = "libHarfBuzzSharp";
#else
        // macOS/Windows/Linux/Android all resolve this through the loader's
        // usual lib-prefix and extension probing: libHarfBuzzSharp.dylib,
        // libHarfBuzzSharp.dll, libHarfBuzzSharp.so.
        private const string Lib = "HarfBuzzSharp";
#endif
        internal const int HB_MEMORY_MODE_READONLY = 1;

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_version_string();

        // --- blob / face / font ---

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_blob_create(IntPtr data, uint length, int memoryMode, IntPtr userData, IntPtr destroyFunc);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_blob_destroy(IntPtr blob);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_face_create(IntPtr blob, uint index);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_face_destroy(IntPtr face);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint hb_face_get_upem(IntPtr face);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_face_make_immutable(IntPtr face);

        // --- subsetting (harfbuzz-subset; a separate library in HarfBuzz's
        //     build, and the reason every platform binary has to be checked
        //     for it rather than assumed to have it) ---

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_subset_input_create_or_fail();

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_subset_input_destroy(IntPtr input);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int hb_face_is_immutable(IntPtr face);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_font_create(IntPtr face);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_font_destroy(IntPtr font);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int hb_font_get_h_extents(IntPtr font, out HBFontExtents extents);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int hb_font_get_nominal_glyph(IntPtr font, uint unicode, out uint glyph);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int hb_font_get_glyph_extents(IntPtr font, uint glyph,
            out HBGlyphExtents extents);

        // --- variable fonts ---

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern int hb_ot_var_has_data(IntPtr face);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint hb_ot_var_get_axis_count(IntPtr face);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern unsafe uint hb_ot_var_get_axis_infos(IntPtr face, uint startOffset,
            ref uint axesCount, HBVarAxisInfo* axesArray);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern unsafe void hb_font_set_variations(IntPtr font,
            HBVariation* variations, uint variationsLength);

        // --- buffer / shaping ---

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_buffer_create();

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_buffer_destroy(IntPtr buffer);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_buffer_reset(IntPtr buffer);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern unsafe void hb_buffer_add_utf16(IntPtr buffer, ushort* text, int textLength, uint itemOffset, int itemLength);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_buffer_guess_segment_properties(IntPtr buffer);

        internal const int HB_DIRECTION_LTR = 4;
        internal const int HB_DIRECTION_RTL = 5;

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_buffer_set_direction(IntPtr buffer, int direction);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_shape(IntPtr font, IntPtr buffer, IntPtr features, uint numFeatures);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern unsafe HBGlyphInfo* hb_buffer_get_glyph_infos(IntPtr buffer, out uint length);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern unsafe HBGlyphPosition* hb_buffer_get_glyph_positions(IntPtr buffer, out uint length);

        // --- draw (outline extraction) ---

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void DrawMoveToFunc(IntPtr dfuncs, IntPtr drawData, IntPtr drawState, float toX, float toY, IntPtr userData);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void DrawLineToFunc(IntPtr dfuncs, IntPtr drawData, IntPtr drawState, float toX, float toY, IntPtr userData);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void DrawQuadraticToFunc(IntPtr dfuncs, IntPtr drawData, IntPtr drawState, float controlX, float controlY, float toX, float toY, IntPtr userData);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void DrawCubicToFunc(IntPtr dfuncs, IntPtr drawData, IntPtr drawState, float control1X, float control1Y, float control2X, float control2Y, float toX, float toY, IntPtr userData);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        internal delegate void DrawClosePathFunc(IntPtr dfuncs, IntPtr drawData, IntPtr drawState, IntPtr userData);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr hb_draw_funcs_create();

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_draw_funcs_destroy(IntPtr dfuncs);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_draw_funcs_set_move_to_func(IntPtr dfuncs, DrawMoveToFunc func, IntPtr userData, IntPtr destroy);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_draw_funcs_set_line_to_func(IntPtr dfuncs, DrawLineToFunc func, IntPtr userData, IntPtr destroy);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_draw_funcs_set_quadratic_to_func(IntPtr dfuncs, DrawQuadraticToFunc func, IntPtr userData, IntPtr destroy);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_draw_funcs_set_cubic_to_func(IntPtr dfuncs, DrawCubicToFunc func, IntPtr userData, IntPtr destroy);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_draw_funcs_set_close_path_func(IntPtr dfuncs, DrawClosePathFunc func, IntPtr userData, IntPtr destroy);

        [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
        internal static extern void hb_font_draw_glyph(IntPtr font, uint glyph, IntPtr dfuncs, IntPtr drawData);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HBGlyphInfo
    {
        public uint Codepoint; // glyph id after shaping
        public uint Mask;
        public uint Cluster;   // UTF-16 code-unit index into the source string
        public uint Var1;
        public uint Var2;
    }

    /// <summary>
    /// A glyph's ink box. Y grows upward, so <see cref="Height"/> is negative:
    /// the box runs from the bearing downward.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct HBGlyphExtents
    {
        public int XBearing, YBearing, Width, Height;
    }

    /// <summary>hb_font_extents_t: three metrics plus nine private fields.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct HBFontExtents
    {
        public int Ascender;
        public int Descender;
        public int LineGap;
        private int _reserved9, _reserved8, _reserved7, _reserved6, _reserved5;
        private int _reserved4, _reserved3, _reserved2, _reserved1;
    }

    /// <summary>hb_variation_t: one variation axis setting.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct HBVariation
    {
        public uint Tag;
        public float Value;
    }

    /// <summary>hb_ot_var_axis_info_t.</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct HBVarAxisInfo
    {
        public uint AxisIndex;
        public uint Tag;
        public uint NameId;
        public uint Flags;
        public float MinValue;
        public float DefaultValue;
        public float MaxValue;
        private uint _reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct HBGlyphPosition
    {
        public int XAdvance; // font units
        public int YAdvance;
        public int XOffset;
        public int YOffset;
        public uint Var;
    }
}
