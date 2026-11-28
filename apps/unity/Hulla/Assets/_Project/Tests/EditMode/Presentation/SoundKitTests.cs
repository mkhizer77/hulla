using System;
using Hulla.Presentation.Audio;
using NUnit.Framework;

namespace Hulla.Presentation.Tests
{
    /// <summary>The placeholder sounds (GDD 16.2) are short, within level, and not silent.</summary>
    public sealed class SoundKitTests
    {
        [Test]
        public void EverySoundIsShortLoudEnoughAndNeverClips()
        {
            foreach (Sound sound in Enum.GetValues(typeof(Sound)))
            {
                var samples = SoundKit.Samples(sound);
                Assert.Greater(samples.Length, 0, sound.ToString());
                Assert.LessOrEqual(samples.Length, SoundKit.SampleRate / 2, sound + " stays under half a second");
                var peak = 0f;
                foreach (var s in samples)
                {
                    peak = Math.Max(peak, Math.Abs(s));
                }

                Assert.LessOrEqual(peak, 1f, sound + " does not clip");
                Assert.Greater(peak, 0.2f, sound + " is audible");
            }
        }

        [Test]
        public void TheDhabaSetSoundsItsOwnAndStaysWithinLevel()
        {
            foreach (Sound sound in Enum.GetValues(typeof(Sound)))
            {
                var samples = SoundKit.Samples(sound, SoundKit.Dhaba);
                Assert.Greater(samples.Length, 0, sound.ToString());
                Assert.LessOrEqual(samples.Length, SoundKit.SampleRate / 2, sound + " stays under half a second");
                var peak = 0f;
                foreach (var s in samples)
                {
                    peak = Math.Max(peak, Math.Abs(s));
                }

                Assert.LessOrEqual(peak, 1f, sound + " does not clip");
                Assert.Greater(peak, 0.2f, sound + " is audible");
            }

            foreach (var own in new[] { Sound.CardTap, Sound.Slam, Sound.Stamp, Sound.Escape, Sound.Sting, Sound.Tick })
            {
                CollectionAssert.AreNotEqual(SoundKit.Samples(own), SoundKit.Samples(own, SoundKit.Dhaba), own + " differs from the classic set");
            }

            CollectionAssert.AreEqual(SoundKit.Samples(Sound.Slam), SoundKit.Samples(Sound.Slam, "sounds_classic"), "the classic set is the default");
        }

        private static readonly Sound[] RungSounds =
        {
            Sound.RungCall, Sound.RungKaat, Sound.RungPile, Sound.RungOneMore,
            Sound.RungDealWon, Sound.RungDealLost, Sound.RungCourt, Sound.RungGoonCourt,
        };

        private static float Level(float[] samples)
        {
            var sum = 0.0;
            foreach (var s in samples)
            {
                sum += s * s;
            }

            return (float)Math.Sqrt(sum / samples.Length);
        }

        [Test]
        public void TheRungTableHasItsOwnSoundsAndBorrowsNoneOfThullas()
        {
            var thulla = new[] { Sound.Deal, Sound.CardTap, Sound.Slam, Sound.Stamp, Sound.Pickup, Sound.Escape, Sound.Sting, Sound.Tick, Sound.Ui };
            for (var i = 0; i < RungSounds.Length; i++)
            {
                var samples = SoundKit.Samples(RungSounds[i]);
                Assert.GreaterOrEqual(samples.Length, SoundKit.SampleRate / 10, RungSounds[i] + " lasts at least a tenth of a second");
                Assert.LessOrEqual(samples.Length, SoundKit.SampleRate / 2, RungSounds[i] + " stays under half a second");
                Assert.Greater(Level(samples), 0.03f, RungSounds[i] + " is not silent");
                foreach (var other in thulla)
                {
                    CollectionAssert.AreNotEqual(SoundKit.Samples(other), samples, RungSounds[i] + " is not " + other);
                }

                for (var j = 0; j < i; j++)
                {
                    CollectionAssert.AreNotEqual(SoundKit.Samples(RungSounds[j]), samples, RungSounds[i] + " is not " + RungSounds[j]);
                }
            }
        }

        [Test]
        public void TheGoonCourtIsLouderThanTheCourtAndOneMoreIsTheQuietest()
        {
            Assert.Greater(Level(SoundKit.Samples(Sound.RungGoonCourt)), 1.3f * Level(SoundKit.Samples(Sound.RungCourt)));
            var oneMore = SoundKit.Samples(Sound.RungOneMore);
            var peak = 0f;
            foreach (var s in oneMore)
            {
                peak = Math.Max(peak, Math.Abs(s));
            }

            Assert.Less(peak, 0.45f, "one more stays quiet");
            foreach (var sound in RungSounds)
            {
                if (sound != Sound.RungOneMore)
                {
                    Assert.Greater(Level(SoundKit.Samples(sound)), Level(oneMore), sound + " is louder than one more");
                }
            }
        }

        [Test]
        public void EverySoundSetResolvesTheRungSoundsToTheClassicOnes()
        {
            foreach (var set in new[] { SoundKit.Dhaba, "sounds_classic", "sounds_unknown", null })
            {
                foreach (var sound in RungSounds)
                {
                    CollectionAssert.AreEqual(SoundKit.Samples(sound), SoundKit.Samples(sound, set), sound + " in " + (set ?? "no set"));
                }
            }
        }

        [Test]
        public void ATrickClimbsAPentatonicScaleAndStopsAtTheOctave()
        {
            Assert.AreEqual(1f, SoundKit.TrickPitch(0));
            Assert.Less(SoundKit.TrickPitch(1), SoundKit.TrickPitch(2));
            Assert.Less(SoundKit.TrickPitch(4), SoundKit.TrickPitch(5));
            Assert.AreEqual(2f, SoundKit.TrickPitch(5));
            Assert.AreEqual(2f, SoundKit.TrickPitch(9), "a six-seat trick holds the octave");
        }
    }
}
