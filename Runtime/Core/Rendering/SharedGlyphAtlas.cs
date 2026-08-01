using UnityEngine;

namespace HappyText
{
    /// <summary>
    /// The process-wide glyph atlas and the material that samples it.
    ///
    /// One atlas is the point: rasterized glyphs are keyed by font, size bucket
    /// and variation instance, so every label in the project shares the same
    /// cache — a second label showing the same text costs nothing to rasterize.
    /// Sharing the material matters just as much: uGUI can only batch draws
    /// that use the same material, so a per-label material instance would put
    /// every label in its own draw call.
    /// </summary>
    public static class SharedGlyphAtlas
    {
        private const string ShaderName = "HappyText/SDF";

        private static GlyphAtlas s_atlas;
        private static Material s_material;
        private static int s_references;

        /// <summary>The shared atlas, creating it on first use.</summary>
        public static GlyphAtlas Atlas => s_atlas ??= Create();

        /// <summary>True when an atlas exists — asking does not create one.</summary>
        public static bool Exists => s_atlas != null;

        private static GlyphAtlas Create()
        {
            var settings = HappyTextSettings.Instance;
            s_atlas = new GlyphAtlas(settings != null
                ? settings.AtlasSettings
                : GlyphAtlasSettings.Default);

            // Prewarm after the field is assigned: the charset rasterizes into
            // this atlas, and going through the property would recurse.
            if (Application.isPlaying && settings != null && settings.PrewarmCharset != null)
            {
                var report = settings.PrewarmCharset.Prewarm(s_atlas);
                if (report.Baked > 0) Debug.Log($"HappyText {report}");
            }
            return s_atlas;
        }

        /// <summary>
        /// Rebuilds the atlas against the current project settings, throwing
        /// away every cached tile. Only worth calling when the budget itself
        /// changes — the editor does it when the setting is edited.
        /// </summary>
        public static void Reconfigure() => Reconfigure(force: false);

        /// <summary>
        /// Same, but <paramref name="force"/> rebuilds even when the budget is
        /// unchanged — benchmarks need every run to start from an empty atlas.
        /// </summary>
        public static void Reconfigure(bool force)
        {
            var settings = HappyTextSettings.Instance;
            var wanted = settings != null ? settings.AtlasSettings : GlyphAtlasSettings.Default;
            if (!force && s_atlas != null && s_atlas.Settings.Equals(wanted)) return;

            s_atlas?.Dispose();
            s_atlas = null;
            if (s_references == 0) return;

            var rebuilt = Create();
            if (s_material != null) s_material.SetTexture("_GlyphTex", rebuilt.Texture);
        }

        /// <summary>
        /// The shared SDF material. Returns null (with an error logged once) if
        /// the shader is missing from the build.
        /// </summary>
        public static Material Material
        {
            get
            {
                if (s_material != null) return s_material;

                var shader = Shader.Find(ShaderName);
                if (shader == null)
                {
                    Debug.LogError($"{ShaderName} shader not found — add it to Always Included Shaders.");
                    return null;
                }
                s_material = new Material(shader)
                {
                    name = "HappyText SDF (shared)",
                    hideFlags = HideFlags.HideAndDontSave,
                };
                s_material.SetTexture("_GlyphTex", Atlas.Texture);
                return s_material;
            }
        }

        /// <summary>Takes a reference to the shared atlas; pair with <see cref="Release"/>.</summary>
        public static GlyphAtlas Acquire()
        {
            s_references++;
            return Atlas;
        }

        /// <summary>
        /// Drops a reference. The atlas and material are destroyed when the last
        /// user goes away, so entering and leaving play mode does not leak them.
        /// </summary>
        public static void Release()
        {
            if (--s_references > 0) return;
            s_references = 0;

            s_atlas?.Dispose();
            s_atlas = null;
            if (s_material == null) return;

            if (Application.isPlaying) Object.Destroy(s_material);
            else Object.DestroyImmediate(s_material);
            s_material = null;
        }
    }
}
