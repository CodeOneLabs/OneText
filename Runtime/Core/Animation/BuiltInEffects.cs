using System;
using System.Collections.Generic;
using UnityEngine;

namespace HappyText
{
    /// <summary>
    /// The effects that ship in the box, and the registry markup looks them up
    /// in.
    ///
    /// Shipping these at all is the position: in the TextMesh Pro world a
    /// dialogue box that types, shakes and fades is the engine plus a paid
    /// animation asset stacked on top, each keeping its own model of which
    /// character is where. Here they are ten small structs over the engine's
    /// own cluster mapping, and adding an eleventh from user code is one
    /// <see cref="Register"/> call.
    ///
    /// Every name here is ours. The clean-room rule in CONTRIBUTING.md applies
    /// to animation assets as much as to text engines: feature-level
    /// inspiration is fine, borrowed vocabulary is not.
    /// </summary>
    /// <summary>Which of the four tag parameters an effect reads.</summary>
    [Flags]
    public enum EffectParamUse
    {
        None = 0,
        Amplitude = 1,
        Frequency = 2,
        Speed = 4,
        Extra = 8,
    }

    public static class BuiltInEffects
    {
        private static readonly Dictionary<string, Func<TextEffectParameters, ITextEffect>> s_registry =
            new Dictionary<string, Func<TextEffectParameters, ITextEffect>>(StringComparer.Ordinal);

        private static readonly Dictionary<string, (TextEffectParameters Defaults, EffectParamUse Uses)>
            s_info = new Dictionary<string, (TextEffectParameters, EffectParamUse)>(StringComparer.Ordinal);

        static BuiltInEffects()
        {
            // The defaults here mirror each effect struct's constructor — they
            // exist so tooling (the inspector's effect table) can SHOW what an
            // unparameterised tag will do, which a NaN cannot.
            Register("wave", p => new Wave(p),
                new TextEffectParameters(4f, 0.6f, 4f, float.NaN),
                EffectParamUse.Amplitude | EffectParamUse.Frequency | EffectParamUse.Speed);
            Register("shake", p => new Shake(p),
                new TextEffectParameters(2f, float.NaN, 24f, float.NaN),
                EffectParamUse.Amplitude | EffectParamUse.Speed);
            Register("wobble", p => new Wobble(p),
                new TextEffectParameters(8f, 0.8f, 3f, float.NaN),
                EffectParamUse.Amplitude | EffectParamUse.Frequency | EffectParamUse.Speed);
            Register("bounce", p => new Bounce(p),
                new TextEffectParameters(6f, 0.5f, 3f, float.NaN),
                EffectParamUse.Amplitude | EffectParamUse.Frequency | EffectParamUse.Speed);
            Register("rainbow", p => new Rainbow(p),
                new TextEffectParameters(float.NaN, 0.08f, 0.35f, 0.85f),
                EffectParamUse.Frequency | EffectParamUse.Speed | EffectParamUse.Extra);
            Register("pulse", p => new Pulse(p),
                new TextEffectParameters(0.12f, 0.4f, 4f, float.NaN),
                EffectParamUse.Amplitude | EffectParamUse.Frequency | EffectParamUse.Speed);
            Register("fade", p => new FadeIn(p),
                new TextEffectParameters(float.NaN, float.NaN, 0.25f, float.NaN),
                EffectParamUse.Speed);
            Register("rise", p => new RiseIn(p),
                new TextEffectParameters(10f, float.NaN, 0.3f, float.NaN),
                EffectParamUse.Amplitude | EffectParamUse.Speed);
            Register("swell", p => new SwellIn(p),
                new TextEffectParameters(0.6f, float.NaN, 0.25f, float.NaN),
                EffectParamUse.Amplitude | EffectParamUse.Speed);
        }

        /// <summary>
        /// Adds or replaces an effect. The name is what
        /// <c>&lt;name amp=… freq=…&gt;</c> looks up, and a name markup cannot
        /// resolve stays literal text — the same rule every other tag follows.
        /// </summary>
        public static void Register(string name, Func<TextEffectParameters, ITextEffect> factory) =>
            Register(name, factory, TextEffectParameters.Default,
                EffectParamUse.Amplitude | EffectParamUse.Frequency | EffectParamUse.Speed |
                EffectParamUse.Extra);

        /// <summary>
        /// Same, declaring the defaults an unparameterised tag gets and which
        /// parameters the effect reads at all — what lets tooling present the
        /// effect honestly instead of offering knobs that do nothing.
        /// </summary>
        public static void Register(string name, Func<TextEffectParameters, ITextEffect> factory,
            in TextEffectParameters defaults, EffectParamUse uses)
        {
            if (string.IsNullOrEmpty(name) || factory == null) return;
            s_registry[name] = factory;
            s_info[name] = (defaults, uses);
        }

        /// <summary>True if markup should treat this name as an effect tag.</summary>
        public static bool Has(string name) => s_registry.ContainsKey(name);

        /// <summary>Builds an effect by name, or null.</summary>
        public static ITextEffect Create(string name, in TextEffectParameters parameters) =>
            s_registry.TryGetValue(name, out var factory) ? factory(parameters) : null;

        /// <summary>Every registered name, for tooling and error messages.</summary>
        public static IEnumerable<string> Names => s_registry.Keys;

        /// <summary>The values an unparameterised tag runs with.</summary>
        public static TextEffectParameters DefaultsOf(string name) =>
            s_info.TryGetValue(name, out var info) ? info.Defaults : TextEffectParameters.Default;

        /// <summary>Which parameters the effect actually reads.</summary>
        public static EffectParamUse UsesOf(string name) =>
            s_info.TryGetValue(name, out var info)
                ? info.Uses
                : EffectParamUse.Amplitude | EffectParamUse.Frequency | EffectParamUse.Speed |
                  EffectParamUse.Extra;

        // ------------------------------------------------------------ movement

        /// <summary>A travelling sine: the classic wave along a line of text.</summary>
        private readonly struct Wave : ITextEffect
        {
            private readonly float _amplitude, _frequency, _speed;

            public Wave(in TextEffectParameters p)
            {
                _amplitude = float.IsNaN(p.Amplitude) ? 4f : p.Amplitude;
                _frequency = float.IsNaN(p.Frequency) ? 0.6f : p.Frequency;
                _speed = float.IsNaN(p.Speed) ? 4f : p.Speed;
            }

            public TextEffectOutput Evaluate(in TextEffectInput input)
            {
                var output = TextEffectOutput.Identity;
                // Phase from the cluster index, not from the x position: that
                // is what makes the wave travel through the text in reading
                // order, and it is the same in a right-to-left line.
                output.Translate = new Vector2(0f,
                    Mathf.Sin(input.Time * _speed + input.Cluster * _frequency) * _amplitude);
                return output;
            }
        }

        /// <summary>Per-cluster jitter, uncorrelated between neighbours.</summary>
        private readonly struct Shake : ITextEffect
        {
            private readonly float _amplitude, _speed;

            public Shake(in TextEffectParameters p)
            {
                _amplitude = float.IsNaN(p.Amplitude) ? 2f : p.Amplitude;
                _speed = float.IsNaN(p.Speed) ? 24f : p.Speed;
            }

            public TextEffectOutput Evaluate(in TextEffectInput input)
            {
                var output = TextEffectOutput.Identity;
                // Value noise rather than Random: an effect must be a pure
                // function of its input, or two labels showing the same text
                // shake differently and a paused game keeps twitching.
                float t = input.Time * _speed;
                output.Translate = new Vector2(
                    Noise(input.Cluster * 7.13f + t) * _amplitude,
                    Noise(input.Cluster * 3.71f + t + 41.7f) * _amplitude);
                return output;
            }
        }

        /// <summary>A slow rotation back and forth.</summary>
        private readonly struct Wobble : ITextEffect
        {
            private readonly float _amplitude, _frequency, _speed;

            public Wobble(in TextEffectParameters p)
            {
                _amplitude = float.IsNaN(p.Amplitude) ? 8f : p.Amplitude;
                _frequency = float.IsNaN(p.Frequency) ? 0.8f : p.Frequency;
                _speed = float.IsNaN(p.Speed) ? 3f : p.Speed;
            }

            public TextEffectOutput Evaluate(in TextEffectInput input)
            {
                var output = TextEffectOutput.Identity;
                output.RotationDegrees =
                    Mathf.Sin(input.Time * _speed + input.Cluster * _frequency) * _amplitude;
                return output;
            }
        }

        /// <summary>A hop that runs along the text and lands.</summary>
        private readonly struct Bounce : ITextEffect
        {
            private readonly float _amplitude, _frequency, _speed;

            public Bounce(in TextEffectParameters p)
            {
                _amplitude = float.IsNaN(p.Amplitude) ? 6f : p.Amplitude;
                _frequency = float.IsNaN(p.Frequency) ? 0.5f : p.Frequency;
                _speed = float.IsNaN(p.Speed) ? 3f : p.Speed;
            }

            public TextEffectOutput Evaluate(in TextEffectInput input)
            {
                var output = TextEffectOutput.Identity;
                float phase = input.Time * _speed - input.Cluster * _frequency;
                // abs(sin) rather than sin: a bounce touches the floor and comes
                // back up, it does not sink through it.
                output.Translate = new Vector2(0f, Mathf.Abs(Mathf.Sin(phase)) * _amplitude);
                return output;
            }
        }

        // -------------------------------------------------------------- colour

        /// <summary>A hue sweep along the text.</summary>
        private readonly struct Rainbow : ITextEffect
        {
            private readonly float _frequency, _speed, _saturation;

            public Rainbow(in TextEffectParameters p)
            {
                _frequency = float.IsNaN(p.Frequency) ? 0.08f : p.Frequency;
                _speed = float.IsNaN(p.Speed) ? 0.35f : p.Speed;
                _saturation = float.IsNaN(p.Extra) ? 0.85f : Mathf.Clamp01(p.Extra);
            }

            public TextEffectOutput Evaluate(in TextEffectInput input)
            {
                var output = TextEffectOutput.Identity;
                float hue = Mathf.Repeat(input.Cluster * _frequency + input.Time * _speed, 1f);
                output.Tint = Color.HSVToRGB(hue, _saturation, 1f);
                return output;
            }
        }

        /// <summary>Breathing scale.</summary>
        private readonly struct Pulse : ITextEffect
        {
            private readonly float _amplitude, _frequency, _speed;

            public Pulse(in TextEffectParameters p)
            {
                _amplitude = float.IsNaN(p.Amplitude) ? 0.12f : p.Amplitude;
                _frequency = float.IsNaN(p.Frequency) ? 0.4f : p.Frequency;
                _speed = float.IsNaN(p.Speed) ? 4f : p.Speed;
            }

            public TextEffectOutput Evaluate(in TextEffectInput input)
            {
                var output = TextEffectOutput.Identity;
                float s = 1f + Mathf.Sin(input.Time * _speed + input.Cluster * _frequency) * _amplitude;
                output.Scale = new Vector2(s, s);
                return output;
            }
        }

        // ---------------------------------------------------------- appearance
        //
        // These key off reveal progress rather than wall time, which is the
        // difference between "the label has been alive for two seconds" and
        // "this character's turn just came". A typewriter with a fade has to
        // mean the second one.

        private readonly struct FadeIn : ITextEffect
        {
            private readonly float _duration;

            public FadeIn(in TextEffectParameters p) =>
                _duration = float.IsNaN(p.Speed) ? 0.25f : Mathf.Max(0.0001f, p.Speed);

            public TextEffectOutput Evaluate(in TextEffectInput input)
            {
                var output = TextEffectOutput.Identity;
                float t = Mathf.Clamp01(input.TimeSinceReveal / _duration);
                output.Tint = new Color(1f, 1f, 1f, t);
                return output;
            }
        }

        private readonly struct RiseIn : ITextEffect
        {
            private readonly float _amplitude, _duration;

            public RiseIn(in TextEffectParameters p)
            {
                _amplitude = float.IsNaN(p.Amplitude) ? 10f : p.Amplitude;
                _duration = float.IsNaN(p.Speed) ? 0.3f : Mathf.Max(0.0001f, p.Speed);
            }

            public TextEffectOutput Evaluate(in TextEffectInput input)
            {
                var output = TextEffectOutput.Identity;
                float t = Mathf.Clamp01(input.TimeSinceReveal / _duration);
                float eased = 1f - (1f - t) * (1f - t);
                output.Translate = new Vector2(0f, -(1f - eased) * _amplitude);
                output.Tint = new Color(1f, 1f, 1f, eased);
                return output;
            }
        }

        private readonly struct SwellIn : ITextEffect
        {
            private readonly float _amplitude, _duration;

            public SwellIn(in TextEffectParameters p)
            {
                _amplitude = float.IsNaN(p.Amplitude) ? 0.6f : p.Amplitude;
                _duration = float.IsNaN(p.Speed) ? 0.25f : Mathf.Max(0.0001f, p.Speed);
            }

            public TextEffectOutput Evaluate(in TextEffectInput input)
            {
                var output = TextEffectOutput.Identity;
                float t = Mathf.Clamp01(input.TimeSinceReveal / _duration);
                float eased = 1f - (1f - t) * (1f - t);
                float s = Mathf.Lerp(1f - _amplitude, 1f, eased);
                output.Scale = new Vector2(s, s);
                output.Tint = new Color(1f, 1f, 1f, eased);
                return output;
            }
        }

        /// <summary>
        /// Deterministic value noise in [-1, 1]. Not a good noise function; a
        /// good enough one, with no state and no allocation, which is what an
        /// effect running per cluster per frame actually needs.
        /// </summary>
        private static float Noise(float x)
        {
            float s = Mathf.Sin(x) * 43758.5453f;
            return (s - Mathf.Floor(s)) * 2f - 1f;
        }
    }
}
