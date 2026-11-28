using System;

namespace Hulla.Presentation.Audio
{
    /// <summary>The table's sound events (GDD 16.2), and the Rung table's own (Rung design 9.3).</summary>
    public enum Sound
    {
        Deal,
        CardTap,
        Slam,
        Stamp,
        Pickup,
        Escape,
        Sting,
        Tick,
        Ui,

        /// <summary>The rung is named (Rung design 9.2).</summary>
        RungCall,

        /// <summary>A rung cuts the trick (Rung design 9.3).</summary>
        RungKaat,

        /// <summary>The pile sweeps to a team (RG17).</summary>
        RungPile,

        /// <summary>A run is alive: one more trick takes the pile. Quiet.</summary>
        RungOneMore,
        RungDealWon,
        RungDealLost,
        RungCourt,

        /// <summary>The louder court: the dealer's team's, or all thirteen tricks.</summary>
        RungGoonCourt,
    }

    /// <summary>
    /// Placeholder sound effects synthesised at start-up so the table has a voice before the recorded
    /// set lands (GDD 16.2; the audio track replaces the clips, not the calls). Pure sample maths, so
    /// the clips can be checked for length and level without an audio device.
    /// </summary>
    public static class SoundKit
    {
        public const int SampleRate = 22050;

        /// <summary>The pentatonic steps a trick climbs, one per card (design 7.4), as pitch multipliers.</summary>
        public static float TrickPitch(int cardIndex)
        {
            var steps = new[] { 1f, 1.125f, 1.25f, 1.5f, 1.6667f, 2f };
            return steps[Math.Clamp(cardIndex, 0, steps.Length - 1)];
        }

        /// <summary>The Dhaba sound set (catalog sounds_dhaba): wood, tabla, a steel cup and harmonium.</summary>
        public const string Dhaba = "sounds_dhaba";

        /// <summary>
        /// The clip for a sound in the player's equipped set; an unknown or null set is the classic one,
        /// and a sound a set does not have (Rung's, today) is the classic one too.
        /// </summary>
        public static float[] Samples(Sound sound, string? set)
        {
            if (set != Dhaba)
            {
                return Samples(sound);
            }

            switch (sound)
            {
                case Sound.CardTap: return Tone(0.09f, 140f, 30f, noise: 0.5f, noiseDecay: 90f);
                case Sound.Slam: return Tabla();
                case Sound.Stamp: return Cup();
                case Sound.Escape: return Harmonium(new[] { 392f, 494f, 587f }, 0.45f, 0f);
                case Sound.Sting: return Harmonium(new[] { 349f, 294f }, 0.5f, 0.22f);
                case Sound.Tick: return Tone(0.035f, 820f, 90f, noise: 0.15f, noiseDecay: 200f);
                default: return Samples(sound);
            }
        }

        public static float[] Samples(Sound sound)
        {
            switch (sound)
            {
                case Sound.Deal: return Deal();
                case Sound.CardTap: return Tone(0.07f, 190f, 38f, noise: 0.35f, noiseDecay: 140f);
                case Sound.Slam: return Tone(0.16f, 85f, 22f, noise: 0.6f, noiseDecay: 60f);
                case Sound.Stamp: return Tone(0.12f, 140f, 30f, noise: 0.2f, noiseDecay: 90f, square: true);
                case Sound.Pickup: return Swoosh(0.32f);
                case Sound.Escape: return Chime();
                case Sound.Sting: return Sting();
                case Sound.Tick: return Tone(0.03f, 1200f, 120f);
                case Sound.RungCall: return RungCall();
                case Sound.RungKaat: return RungKaat();
                case Sound.RungPile: return RungPile();
                case Sound.RungOneMore: return RungOneMore();
                case Sound.RungDealWon: return RungDealWon();
                case Sound.RungDealLost: return RungDealLost();
                case Sound.RungCourt: return RungCourt(false);
                case Sound.RungGoonCourt: return RungCourt(true);
                default: return Tone(0.025f, 620f, 110f);
            }
        }

        /// <summary>Two rising notes, like a hand bell: the rung is named.</summary>
        private static float[] RungCall()
        {
            var samples = new float[(int)(0.42f * SampleRate)];
            AddPluck(samples, 0f, 523f, 9f, 0.5f, 0.1f);
            AddPluck(samples, 0.13f, 784f, 7f, 0.55f, 0.1f);
            return Finish(samples);
        }

        /// <summary>A crack and a low thud with a buzzing string under them: the rung lands on the trick.</summary>
        private static float[] RungKaat()
        {
            var samples = new float[(int)(0.26f * SampleRate)];
            AddDrum(samples, 0f, 0.9f, 13);
            AddNoise(samples, 0f, 0.7f, 45f, 17);
            AddPluck(samples, 0f, 196f, 22f, 0.4f, 0.7f);
            return Finish(samples);
        }

        /// <summary>The tricks sweep across the felt, then three pips fill.</summary>
        private static float[] RungPile()
        {
            var samples = new float[(int)(0.48f * SampleRate)];
            AddBreath(samples, 0f, 0.22f, 1.3f, 19);
            AddPluck(samples, 0.2f, 440f, 18f, 0.4f, 0f);
            AddPluck(samples, 0.27f, 554f, 18f, 0.4f, 0f);
            AddPluck(samples, 0.34f, 659f, 16f, 0.45f, 0f);
            return Finish(samples);
        }

        /// <summary>One soft high note: the run is alive.</summary>
        private static float[] RungOneMore()
        {
            var samples = new float[(int)(0.14f * SampleRate)];
            AddPluck(samples, 0f, 880f, 30f, 0.3f, 0f);
            return Finish(samples);
        }

        /// <summary>Three notes climbing a major chord.</summary>
        private static float[] RungDealWon()
        {
            var samples = new float[(int)(0.48f * SampleRate)];
            AddPluck(samples, 0f, 523f, 9f, 0.45f, 0.15f);
            AddPluck(samples, 0.1f, 659f, 9f, 0.45f, 0.15f);
            AddPluck(samples, 0.2f, 784f, 8f, 0.5f, 0.15f);
            return Finish(samples);
        }

        /// <summary>Two soft notes stepping down.</summary>
        private static float[] RungDealLost()
        {
            var samples = new float[(int)(0.48f * SampleRate)];
            AddPluck(samples, 0f, 392f, 7f, 0.4f, 0f);
            AddPluck(samples, 0.2f, 311f, 6f, 0.4f, 0f);
            return Finish(samples);
        }

        /// <summary>
        /// A drum and a held chord: the court. The goon court strikes twice, adds the octave and a
        /// brassier edge, and is the louder of the two (Rung design 9.3).
        /// </summary>
        private static float[] RungCourt(bool goon)
        {
            var samples = new float[(int)(0.5f * SampleRate)];
            AddDrum(samples, 0f, goon ? 1.1f : 0.8f, 23);
            var chord = 0.03f;
            if (goon)
            {
                AddDrum(samples, 0.12f, 1.1f, 29);
                AddNoise(samples, 0.12f, 0.5f, 50f, 31);
                chord = 0.14f;
                AddPluck(samples, chord, 784f, 4f, 0.45f, 0.5f);
            }

            foreach (var hertz in new[] { 392f, 523f, 659f })
            {
                AddPluck(samples, chord, hertz, goon ? 4f : 5f, goon ? 0.45f : 0.3f, goon ? 0.5f : 0.3f);
            }

            return Finish(samples);
        }

        /// <summary>Adds a struck note from `start`: a sine with its octave, and a saw's share for an edge.</summary>
        private static void AddPluck(float[] into, float start, float hertz, float decay, float level, float saw)
        {
            for (var i = (int)(start * SampleRate); i < into.Length; i++)
            {
                var local = i / (float)SampleRate - start;
                var cycle = hertz * local;
                var sine = (float)Math.Sin(2 * Math.PI * cycle);
                var edge = (float)(2.0 * (cycle - Math.Floor(cycle + 0.5)));
                var wave = (1f - saw) * sine + saw * edge + 0.25f * (float)Math.Sin(4 * Math.PI * cycle);
                var envelope = (float)Math.Min(1.0, local * 200.0) * (float)Math.Exp(-local * decay);
                into[i] += wave * envelope * level;
            }
        }

        /// <summary>Adds a low drum from `start`: the pitch falls as it rings, with a slap on top.</summary>
        private static void AddDrum(float[] into, float start, float level, int seed)
        {
            var random = new Random(seed);
            var phase = 0.0;
            for (var i = (int)(start * SampleRate); i < into.Length; i++)
            {
                var local = i / (float)SampleRate - start;
                var hertz = 60f + 110f * (float)Math.Exp(-local * 22f);
                phase += 2 * Math.PI * hertz / SampleRate;
                var body = (float)Math.Sin(phase) * (float)Math.Exp(-local * 11f);
                var slap = 0.35f * ((float)random.NextDouble() * 2f - 1f) * (float)Math.Exp(-local * 140f);
                into[i] += (body + slap) * level;
            }
        }

        /// <summary>Adds a burst of noise from `start` that dies away.</summary>
        private static void AddNoise(float[] into, float start, float level, float decay, int seed)
        {
            var random = new Random(seed);
            for (var i = (int)(start * SampleRate); i < into.Length; i++)
            {
                var local = i / (float)SampleRate - start;
                into[i] += level * ((float)random.NextDouble() * 2f - 1f) * (float)Math.Exp(-local * decay);
            }
        }

        /// <summary>Adds low-passed noise that opens and closes over `seconds`: cards sliding on felt.</summary>
        private static void AddBreath(float[] into, float start, float seconds, float level, int seed)
        {
            var random = new Random(seed);
            var first = (int)(start * SampleRate);
            var count = (int)(seconds * SampleRate);
            var last = 0f;
            for (var i = 0; i < count && first + i < into.Length; i++)
            {
                var k = i / (float)count;
                var white = (float)random.NextDouble() * 2f - 1f;
                last += (0.05f + 0.35f * k) * (white - last);
                into[first + i] += last * (float)Math.Sin(Math.PI * k) * level;
            }
        }

        /// <summary>Soft-clips a mixed buffer in place.</summary>
        private static float[] Finish(float[] samples)
        {
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = Soften(samples[i]);
            }

            return samples;
        }

        private static float[] Tone(float seconds, float hertz, float decay, float noise = 0f, float noiseDecay = 100f, bool square = false)
        {
            var samples = new float[(int)(seconds * SampleRate)];
            var random = new Random(7);
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)SampleRate;
                var wave = (float)Math.Sin(2 * Math.PI * hertz * t);
                if (square)
                {
                    wave = Math.Sign(wave) * 0.6f + wave * 0.4f;
                }

                var value = wave * (float)Math.Exp(-t * decay);
                if (noise > 0f)
                {
                    value += noise * ((float)random.NextDouble() * 2f - 1f) * (float)Math.Exp(-t * noiseDecay);
                }

                samples[i] = Soften(value * 0.8f);
            }

            return samples;
        }

        private static float[] Deal()
        {
            var samples = new float[(int)(0.42f * SampleRate)];
            var random = new Random(11);
            const int clicks = 12;
            var spacing = samples.Length / clicks;
            for (var c = 0; c < clicks; c++)
            {
                var start = c * spacing;
                for (var i = 0; i < 300 && start + i < samples.Length; i++)
                {
                    samples[start + i] += 0.5f * ((float)random.NextDouble() * 2f - 1f) * (float)Math.Exp(-i / 60f);
                }
            }

            return samples;
        }

        private static float[] Swoosh(float seconds)
        {
            var samples = new float[(int)(seconds * SampleRate)];
            var random = new Random(3);
            var last = 0f;
            for (var i = 0; i < samples.Length; i++)
            {
                var k = i / (float)samples.Length;
                // Low-passed noise that opens up as the cards gather: a rising, breathy sweep.
                var white = (float)random.NextDouble() * 2f - 1f;
                var alpha = 0.04f + 0.4f * k;
                last += alpha * (white - last);
                var envelope = (float)Math.Sin(Math.PI * k);
                samples[i] = Soften(last * envelope * 1.6f);
            }

            return samples;
        }

        private static float[] Chime()
        {
            var samples = new float[(int)(0.45f * SampleRate)];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)SampleRate;
                var value = 0.5f * (float)Math.Sin(2 * Math.PI * 880f * t) + 0.3f * (float)Math.Sin(2 * Math.PI * 1320f * t);
                samples[i] = Soften(value * (float)Math.Exp(-t * 7f));
            }

            return samples;
        }

        /// <summary>Two falling notes with a little vibrato: the friendly "you picked up" sting.</summary>
        private static float[] Sting()
        {
            var samples = new float[(int)(0.5f * SampleRate)];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)SampleRate;
                var second = t >= 0.22f;
                var hertz = (second ? 277f : 330f) * (1f + 0.012f * (float)Math.Sin(2 * Math.PI * 6f * t));
                var local = second ? t - 0.22f : t;
                var saw = (float)(2.0 * (hertz * t - Math.Floor(hertz * t + 0.5)));
                var sine = (float)Math.Sin(2 * Math.PI * hertz * t);
                var envelope = (float)Math.Min(1.0, local * 40.0) * (float)Math.Exp(-local * 6f);
                samples[i] = Soften((0.45f * sine + 0.25f * saw) * envelope);
            }

            return samples;
        }

        /// <summary>A tabla "dha": a low drum whose pitch falls as it rings, with a slap on top.</summary>
        private static float[] Tabla()
        {
            var samples = new float[(int)(0.3f * SampleRate)];
            var random = new Random(5);
            var phase = 0.0;
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)SampleRate;
                var hertz = 70f + 90f * (float)Math.Exp(-t * 18f);
                phase += 2 * Math.PI * hertz / SampleRate;
                var body = (float)Math.Sin(phase) * (float)Math.Exp(-t * 9f);
                var slap = 0.4f * ((float)random.NextDouble() * 2f - 1f) * (float)Math.Exp(-t * 120f);
                samples[i] = Soften((body + slap) * 0.9f);
            }

            return samples;
        }

        /// <summary>A steel chai cup struck once: bright, uneven partials that ring a little.</summary>
        private static float[] Cup()
        {
            var samples = new float[(int)(0.35f * SampleRate)];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)SampleRate;
                var value = 0.4f * (float)Math.Sin(2 * Math.PI * 1870f * t) * (float)Math.Exp(-t * 11f)
                    + 0.25f * (float)Math.Sin(2 * Math.PI * 2740f * t) * (float)Math.Exp(-t * 16f)
                    + 0.15f * (float)Math.Sin(2 * Math.PI * 4310f * t) * (float)Math.Exp(-t * 25f);
                samples[i] = Soften(value);
            }

            return samples;
        }

        /// <summary>Harmonium notes, reedy and slightly detuned; with a step the notes follow each other.</summary>
        private static float[] Harmonium(float[] notes, float seconds, float step)
        {
            var samples = new float[(int)(seconds * SampleRate)];
            for (var i = 0; i < samples.Length; i++)
            {
                var t = i / (float)SampleRate;
                var value = 0f;
                for (var n = 0; n < notes.Length; n++)
                {
                    var start = n * step;
                    if (t < start || (step > 0f && n < notes.Length - 1 && t >= start + step))
                    {
                        continue;
                    }

                    var local = t - start;
                    var envelope = (float)Math.Min(1.0, local * 25.0) * (float)Math.Exp(-local * 3.5f);
                    for (var d = -1; d <= 1; d += 2)
                    {
                        var hertz = notes[n] * (1f + d * 0.003f);
                        var cycle = hertz * t;
                        var reed = (float)(2.0 * Math.Abs(2.0 * (cycle - Math.Floor(cycle + 0.5))) - 1.0);
                        value += 0.5f * (0.6f * reed + 0.4f * (float)Math.Sin(2 * Math.PI * hertz * t)) * envelope;
                    }
                }

                samples[i] = Soften(value * (step > 0f ? 0.55f : 0.3f));
            }

            return samples;
        }

        /// <summary>Soft clip so stacked tones never exceed ±1.</summary>
        private static float Soften(float value) => (float)Math.Tanh(value);
    }
}
