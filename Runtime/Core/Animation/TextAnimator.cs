using System.Collections.Generic;
using UnityEngine;

namespace HappyText
{
    /// <summary>
    /// Applies effect spans to a label's tiles, as an
    /// <see cref="ITextQuadModifier"/>.
    ///
    /// It writes quad positions and colours in place and never re-runs shaping
    /// or layout — that is the M8 hook's contract, and it is what makes
    /// animated text cost vertex-write time instead of rebuild time. Nothing
    /// here allocates per frame: the effect list is built when the text is
    /// parsed and evaluated in place afterwards.
    ///
    /// Effects are addressed by grapheme cluster, so a shaking Arabic word
    /// shakes as joined letters and a wave through Hangul moves syllables. That
    /// is the part no animator built on top of a text engine can do, because
    /// from outside there is no way to know which character became which glyph.
    /// </summary>
    public sealed class TextAnimator : ITextQuadModifier
    {
        private readonly List<TextEffectSpan> _spans = new List<TextEffectSpan>();

        /// <summary>Seconds each cluster was revealed at; -1 for not yet.</summary>
        private float[] _revealedAt = System.Array.Empty<float>();

        /// <summary>The effect spans in force. Rebuilt when the text changes.</summary>
        public IReadOnlyList<TextEffectSpan> Spans => _spans;

        /// <summary>True if there is anything to animate.</summary>
        public bool IsEmpty => _spans.Count == 0;

        public void Clear()
        {
            _spans.Clear();
            for (int i = 0; i < _revealedAt.Length; i++) _revealedAt[i] = -1f;
        }

        public void Add(in TextEffectSpan span) => _spans.Add(span);

        /// <summary>
        /// Clears the "shown finished because nothing was advancing the clock"
        /// stamps, so effects play once a clock does start. Without this, the
        /// first frame drawn before anyone set AnimationTime would freeze every
        /// appearance effect as already over.
        /// </summary>
        public void UnlatchFrozenStamps()
        {
            for (int i = 0; i < _revealedAt.Length; i++)
                if (float.IsNegativeInfinity(_revealedAt[i])) _revealedAt[i] = -1f;
        }

        /// <summary>
        /// Records that clusters up to <paramref name="revealed"/> are visible
        /// as of <paramref name="time"/>.
        ///
        /// Appearance effects key off when a cluster's own turn came, not off
        /// when the label started, so the moment has to be remembered per
        /// cluster. Called by the frontend as the reveal advances.
        /// </summary>
        public void NoteReveal(int revealed, int clusterCount, float time)
        {
            if (_revealedAt.Length < clusterCount)
            {
                var grown = new float[Mathf.Max(clusterCount, _revealedAt.Length * 2 + 8)];
                for (int i = 0; i < grown.Length; i++)
                    grown[i] = i < _revealedAt.Length ? _revealedAt[i] : -1f;
                _revealedAt = grown;
            }

            // Everything up to the reveal point that has no time yet is stamped
            // now. A label that starts fully revealed therefore stamps every
            // cluster at the current clock, which is what makes an appearance
            // effect play once on a label nobody is typing rather than never.
            int limit = revealed < 0 ? clusterCount : Mathf.Min(revealed, clusterCount);
            for (int i = 0; i < limit; i++)
                if (_revealedAt[i] < 0f && !float.IsNegativeInfinity(_revealedAt[i]))
                    _revealedAt[i] = time;

            // Clusters past the reveal point are un-revealed again: rewinding a
            // typewriter has to rewind its fades too.
            for (int i = limit; i < clusterCount && i < _revealedAt.Length; i++)
                _revealedAt[i] = -1f;
        }

        public bool Modify(ref TextQuad quad, in TextQuadContext context)
        {
            if (_spans.Count == 0) return true;

            int cluster = quad.FirstGrapheme;
            float revealedAt = cluster >= 0 && cluster < _revealedAt.Length ? _revealedAt[cluster] : 0f;
            var input = new TextEffectInput(
                context.Time,
                cluster,
                context.GraphemeCount,
                revealedAt > float.NegativeInfinity && revealedAt < 0f ? 0f : 1f,
                // A stamp of -infinity means "revealed, and the clock is not
                // running": appearance effects see infinite elapsed time and
                // show themselves finished. Without it a still label with a
                // fade on it is a label with no text.
                float.IsNegativeInfinity(revealedAt) ? float.MaxValue
                    : revealedAt >= 0f ? Mathf.Max(0f, context.Time - revealedAt)
                    : 0f,
                quad.Center);

            var combined = TextEffectOutput.Identity;
            bool any = false;
            for (int i = 0; i < _spans.Count; i++)
            {
                var span = _spans[i];
                if (span.Effect == null || !span.Covers(cluster)) continue;
                float weight = EnvelopeWeight(span.Parameters.Duration, context.Time);
                if (weight <= 0f) continue;
                var output = span.Effect.Evaluate(input);
                combined = combined.Combine(weight < 1f ? output.Faded(weight) : output);
                any = true;
            }
            if (!any) return true;

            Apply(ref quad, combined);
            return quad.Color.a != 0;
        }

        /// <summary>
        /// How much of a time-limited effect (<c>for=</c> on the tag) is still
        /// in force at <paramref name="time"/>: 1 while it runs, easing to 0
        /// over the last stretch, 0 after. No duration (NaN or non-positive)
        /// is always 1. The ease-out is the point — a sine hard-stopped
        /// mid-swing snaps its letter home; one damped to zero settles.
        /// </summary>
        public static float EnvelopeWeight(float duration, float time)
        {
            if (float.IsNaN(duration) || duration <= 0f) return 1f;
            if (time >= duration) return 0f;
            float fade = Mathf.Min(0.15f, duration * 0.25f);
            float weight = Mathf.Clamp01((duration - time) / fade);
            // Smoothstep: the settle decelerates instead of ending on a corner.
            return weight * weight * (3f - 2f * weight);
        }

        /// <summary>
        /// Writes a transform and tint onto a tile.
        ///
        /// Rotation and scale are about the tile's centre, which is the only
        /// pivot that does not make a rotating letter drift off its line.
        /// </summary>
        public static void Apply(ref TextQuad quad, in TextEffectOutput output)
        {
            var centre = quad.Center;

            if (output.Scale != Vector2.one)
            {
                quad.Size = new Vector2(quad.Size.x * output.Scale.x, quad.Size.y * output.Scale.y);
                quad.Position = centre - quad.Size * 0.5f;
            }

            quad.Position += output.Translate;

            // Carried to the emitter, which rotates the four corners about the
            // tile's centre. Displacing the centre about itself — the obvious
            // thing to try when the emitter is axis-aligned — is identically
            // zero, which is a rotation effect that does nothing at all.
            quad.Rotation += output.RotationDegrees;

            if (output.Tint != Color.white)
            {
                var tint = output.Tint;
                quad.Color = new Color32(
                    (byte)Mathf.Clamp(Mathf.RoundToInt(quad.Color.r * tint.r), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(quad.Color.g * tint.g), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(quad.Color.b * tint.b), 0, 255),
                    (byte)Mathf.Clamp(Mathf.RoundToInt(quad.Color.a * tint.a), 0, 255));
            }
        }
    }
}
