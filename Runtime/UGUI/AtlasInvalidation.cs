using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace HappyText.UGUI
{
    /// <summary>
    /// Rebuilds text meshes when the atlas moves tiles under them.
    ///
    /// A mesh bakes the UV rect of every tile it draws, so a tile that is
    /// evicted or relocated by a compaction leaves stale UVs behind — the
    /// wrong glyph, or none. The atlas reports this as a version change, and
    /// graphics registered here rebuild once per change.
    ///
    /// The check runs on its own frame (a hidden driver in play mode, the
    /// editor update loop otherwise) rather than inline, because the version
    /// changes in the middle of a canvas rebuild, and uGUI refuses to queue a
    /// rebuild from inside one.
    /// </summary>
    public static class AtlasInvalidation
    {
        // A rebuild can itself evict, so a starved atlas could rebuild forever.
        // After this many consecutive invalidating frames, back off and say so.
        private const int ThrashLimit = 30;
        private const int BackoffFrames = 120;

        private static readonly List<Graphic> s_users = new List<Graphic>();
        private static GlyphAtlas s_atlas;
        private static int s_version;
        private static int s_consecutive;
        private static int s_backoff;
        private static bool s_warned;
        private static bool s_driving;

        public static void Register(Graphic graphic)
        {
            if (graphic == null || s_users.Contains(graphic)) return;
            s_users.Add(graphic);
            EnsureDriver();
        }

        public static void Unregister(Graphic graphic) => s_users.Remove(graphic);

        /// <summary>Checks the atlas once and rebuilds registered graphics if it changed.</summary>
        public static void Poll()
        {
            if (!SharedGlyphAtlas.Exists) return;

            var atlas = SharedGlyphAtlas.Atlas;
            if (atlas == s_atlas && atlas.Version == s_version)
            {
                s_consecutive = 0;
                return;
            }

            s_atlas = atlas;
            s_version = atlas.Version;

            if (s_backoff > 0)
            {
                s_backoff--;
                return;
            }

            if (++s_consecutive > ThrashLimit)
            {
                s_backoff = BackoffFrames;
                s_consecutive = 0;
                if (!s_warned)
                {
                    s_warned = true;
                    var stats = atlas.GetStats();
                    Debug.LogWarning("HappyText: the glyph atlas is evicting tiles that are still on " +
                        $"screen ({stats.TileCount} tiles, {stats.UsedFraction * 100f:0}% full, " +
                        $"{stats.Evictions} evictions). Raise the atlas budget in " +
                        "Project Settings > HappyText, or draw fewer distinct glyphs and sizes.");
                }
                return;
            }

            for (int i = s_users.Count - 1; i >= 0; i--)
            {
                if (s_users[i] == null) s_users.RemoveAt(i);
                else s_users[i].SetVerticesDirty();
            }
        }

        private static void EnsureDriver()
        {
            if (s_driving) return;
            s_driving = true;

#if UNITY_EDITOR
            UnityEditor.EditorApplication.update += Poll;
#endif
            if (!Application.isPlaying) return;
            var host = new GameObject("HappyText Atlas Watcher") { hideFlags = HideFlags.HideAndDontSave };
            host.AddComponent<AtlasWatcher>();
            Object.DontDestroyOnLoad(host);
        }

        /// <summary>Ticks <see cref="Poll"/> once per frame in play mode.</summary>
        private sealed class AtlasWatcher : MonoBehaviour
        {
            private void LateUpdate() => Poll();
        }
    }
}
