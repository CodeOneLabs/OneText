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
        public static GlyphAtlas Atlas => s_atlas ??= new GlyphAtlas();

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
