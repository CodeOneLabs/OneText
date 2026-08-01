using System.Collections.Generic;
using UnityEngine;

namespace HappyText
{
    /// <summary>
    /// Project-level text defaults: the font a new label starts with, and the
    /// fallback chain every label inherits. Configured once here instead of
    /// per-asset chains that silently miss a script.
    ///
    /// Lives at <c>Assets/Resources/HappyTextSettings.asset</c> so it loads
    /// without any editor code; if it is missing, labels simply have no default
    /// font until one is assigned.
    /// </summary>
    public sealed class HappyTextSettings : ScriptableObject
    {
        /// <summary>Resources path (no extension) the runtime loads from.</summary>
        public const string ResourcePath = "HappyTextSettings";

        [Tooltip("Font assigned to a new label when it has none of its own.")]
        [SerializeField] private HappyFontAsset _defaultFont;

        [Tooltip("Consulted, in order, for characters a label's own fonts do not cover.")]
        [SerializeField] private List<HappyFontAsset> _fallbackFonts = new List<HappyFontAsset>();

        [Tooltip("Default em size for new labels.")]
        [SerializeField] private float _defaultFontSize = 36f;

        private static HappyTextSettings s_instance;
        private static bool s_searched;

        /// <summary>The project's settings, or null when none has been created.</summary>
        public static HappyTextSettings Instance
        {
            get
            {
                if (s_instance == null && !s_searched)
                {
                    s_searched = true;
                    s_instance = Resources.Load<HappyTextSettings>(ResourcePath);
                }
                return s_instance;
            }
            set
            {
                s_instance = value;
                s_searched = true;
            }
        }

        public HappyFontAsset DefaultFont => _defaultFont;

        public IReadOnlyList<HappyFontAsset> FallbackFonts => _fallbackFonts;

        public float DefaultFontSize => _defaultFontSize;

        /// <summary>Forgets the cached instance (editor use, after creating the asset).</summary>
        public static void Invalidate()
        {
            s_instance = null;
            s_searched = false;
        }
    }
}
