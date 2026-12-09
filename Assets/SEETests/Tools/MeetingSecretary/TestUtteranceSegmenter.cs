using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace SEE.Tools.MeetingSecretary
{
    /// <summary>
    /// Tests for <see cref="UtteranceSegmenter"/>.
    /// </summary>
    internal class TestUtteranceSegmenter
    {
        /// <summary>
        /// The sample rate used in all tests (in Hz).
        /// </summary>
        private const int sampleRate = 16000;

        /// <summary>
        /// The number of samples fed at once. Deliberately not a multiple of the
        /// frame size of the segmenter.
        /// </summary>
        private const int chunkSize = 1000;

        /// <summary>
        /// The amplitude of the tone standing in for speech.
        /// </summary>
        private const float toneAmplitude = 0.5f;

        /// <summary>
        /// The amplitude of a quiet background noise. Its level is below
        /// <see cref="UtteranceSegmenter.MinSpeechLevel"/>.
        /// </summary>
        private const float quietNoiseAmplitude = 0.01f;

        /// <summary>
        /// The amplitude of a loud background noise. Its level is more than
        /// <see cref="UtteranceSegmenter.SpeechToNoiseRatio"/> times the level of
        /// the quiet one, but clearly below the level of the tone.
        /// </summary>
        private const float loudNoiseAmplitude = 0.1f;

        /// <summary>
        /// The segmenter under test.
        /// </summary>
        private UtteranceSegmenter segmenter;

        [SetUp]
        public void SetUp()
        {
            segmenter = new UtteranceSegmenter(sampleRate);
        }

        /// <summary>
        /// Pure silence yields no utterance.
        /// </summary>
        [Test]
        public void TestSilence()
        {
            Assert.That(FeedInChunks(Silence(5f)), Is.Empty);
        }

        /// <summary>
        /// One second of a loud tone followed by silence yields exactly one utterance:
        /// the pre-roll, the tone and the silence that ended the utterance.
        /// </summary>
        [Test]
        public void TestToneThenSilence()
        {
            List<float[]> utterances = FeedInChunks(Concat(Silence(0.5f), Tone(1f), Silence(2f)));

            Assert.That(utterances.Count, Is.EqualTo(1));
            float[] utterance = utterances[0];
            int preRoll = Samples(UtteranceSegmenter.PreRollSeconds);
            int expectedLength = preRoll + Samples(1f) + Samples(UtteranceSegmenter.EndSilenceSeconds);
            Assert.That(utterance.Length, Is.EqualTo(expectedLength));

            // The pre-roll is the silence before the tone.
            for (int i = 0; i < preRoll; i++)
            {
                Assert.That(utterance[i], Is.EqualTo(0f), $"Sample {i} of the pre-roll.");
            }
            // The tone starts right after the pre-roll and is complete.
            Assert.That(LargestAmplitude(utterance, preRoll, Samples(1f)), Is.EqualTo(toneAmplitude).Within(0.01f));
        }

        /// <summary>
        /// A short click is dropped.
        /// </summary>
        [Test]
        public void TestClickIsDropped()
        {
            Assert.That(FeedInChunks(Concat(Silence(0.5f), Tone(0.04f), Silence(2f))), Is.Empty);
        }

        /// <summary>
        /// Speech of 25 seconds without a pause long enough to end an utterance is cut
        /// after the maximal utterance length. The rest forms a second utterance.
        /// </summary>
        /// <remarks>The speech must have short breaks like real speech. A tone without
        /// any break would be taken for background noise after
        /// <see cref="UtteranceSegmenter.NoiseWindowSeconds"/>.</remarks>
        [Test]
        public void TestLongSpeechIsCut()
        {
            List<float[]> utterances = FeedInChunks(Concat(Silence(0.5f), GatedTone(25f), Silence(2f)));

            Assert.That(utterances.Count, Is.EqualTo(2));
            int maxLength = Samples(UtteranceSegmenter.MaxUtteranceSeconds);
            Assert.That(utterances[0].Length, Is.EqualTo(maxLength));

            // Nothing is lost: both utterances together are the pre-roll, the tone
            // and the silence that ended the second utterance.
            int totalLength = Samples(UtteranceSegmenter.PreRollSeconds) + Samples(25f)
                + Samples(UtteranceSegmenter.EndSilenceSeconds);
            Assert.That(utterances[1].Length, Is.EqualTo(totalLength - maxLength));
        }

        /// <summary>
        /// Constant background noise alone yields no utterance, even though
        /// it is louder than <see cref="UtteranceSegmenter.MinSpeechLevel"/>.
        /// </summary>
        [Test]
        public void TestBackgroundNoise()
        {
            float[] noise = Noise(10f, 0.05f);

            Assert.That(FeedInChunks(noise), Is.Empty);
            Assert.That(segmenter.NoiseLevel, Is.GreaterThan(UtteranceSegmenter.MinSpeechLevel));
        }

        /// <summary>
        /// A tone that is clearly louder than the background noise is detected.
        /// </summary>
        [Test]
        public void TestToneInBackgroundNoise()
        {
            float[] samples = Noise(4f, 0.05f);
            float[] tone = Tone(1f);
            int toneStart = Samples(1f);
            for (int i = 0; i < tone.Length; i++)
            {
                samples[toneStart + i] += tone[i];
            }

            Assert.That(FeedInChunks(samples).Count, Is.EqualTo(1));
        }

        /// <summary>
        /// Two tones separated by a long silence yield two utterances.
        /// </summary>
        [Test]
        public void TestTwoUtterances()
        {
            float[] samples = Concat(Silence(0.5f), Tone(1f), Silence(1.5f), Tone(1f), Silence(1.5f));
            Assert.That(FeedInChunks(samples).Count, Is.EqualTo(2));
        }

        /// <summary>
        /// A break shorter than <see cref="UtteranceSegmenter.EndSilenceSeconds"/>
        /// does not split an utterance.
        /// </summary>
        [Test]
        public void TestShortBreakDoesNotSplit()
        {
            float[] samples = Concat(Silence(0.5f), Tone(1f), Silence(0.3f), Tone(1f), Silence(1.5f));
            Assert.That(FeedInChunks(samples).Count, Is.EqualTo(1));
        }

        /// <summary>
        /// <see cref="UtteranceSegmenter.Reset"/> discards the utterance being recorded.
        /// </summary>
        [Test]
        public void TestReset()
        {
            Assert.That(FeedInChunks(Concat(Silence(0.5f), Tone(1f))), Is.Empty);
            segmenter.Reset();
            Assert.That(FeedInChunks(Silence(2f)), Is.Empty);

            // The segmenter still works after a reset.
            Assert.That(FeedInChunks(Concat(Tone(1f), Silence(2f))).Count, Is.EqualTo(1));
        }

        /// <summary>
        /// If the player speaks right from the start, with a short break only, the
        /// speech is not taken for background noise: the first utterance is detected
        /// and contains everything from the very beginning.
        /// </summary>
        [Test]
        public void TestSpeechDuringCalibration()
        {
            // The first three parts last exactly as long as the calibration.
            float[] start = Concat(Tone(0.1f), Silence(0.06f), Tone(0.14f));
            Assert.That(start.Length, Is.EqualTo(Samples(UtteranceSegmenter.CalibrationSeconds)));

            List<float[]> utterances = FeedInChunks(Concat(start, Tone(1f), Silence(2f)));

            Assert.That(utterances.Count, Is.EqualTo(1));
            int expectedLength = start.Length + Samples(1f) + Samples(UtteranceSegmenter.EndSilenceSeconds);
            Assert.That(utterances[0].Length, Is.EqualTo(expectedLength));
        }

        /// <summary>
        /// The background noise level measured in the calibration is the level of
        /// the quietest moment, not the average.
        /// </summary>
        [Test]
        public void TestCalibrationTakesQuietestLevel()
        {
            FeedInChunks(Concat(Tone(0.1f), Silence(0.06f), Tone(0.14f)));
            Assert.That(segmenter.NoiseLevel, Is.EqualTo(0f));
        }

        /// <summary>
        /// If it is silent during the calibration, the following speech is detected
        /// as before, and constant background noise is still measured as such.
        /// </summary>
        [Test]
        public void TestSilenceDuringCalibration()
        {
            float[] silence = Silence(UtteranceSegmenter.CalibrationSeconds);
            List<float[]> utterances = FeedInChunks(Concat(silence, Tone(1f), Silence(2f)));

            Assert.That(utterances.Count, Is.EqualTo(1));
            int expectedLength = silence.Length + Samples(1f) + Samples(UtteranceSegmenter.EndSilenceSeconds);
            Assert.That(utterances[0].Length, Is.EqualTo(expectedLength));

            // The level (root mean square) of evenly distributed noise is its
            // amplitude divided by the square root of 3.
            const float amplitude = 0.05f;
            segmenter = new UtteranceSegmenter(sampleRate);
            FeedInChunks(Noise(UtteranceSegmenter.CalibrationSeconds, amplitude));
            Assert.That(segmenter.NoiseLevel, Is.EqualTo(amplitude / (float)Math.Sqrt(3)).Within(0.005f));
        }

        /// <summary>
        /// If the background gets permanently louder by more than
        /// <see cref="UtteranceSegmenter.SpeechToNoiseRatio"/>, it is taken for speech
        /// only until the noise measurement has taken over the new level. It does not
        /// keep the segmenter in the speaking state for good, which would produce an
        /// utterance of nothing but noise every <see cref="UtteranceSegmenter.MaxUtteranceSeconds"/>.
        /// </summary>
        [Test]
        public void TestLouderBackgroundIsNotSpeechForever()
        {
            List<float[]> utterances = FeedInChunks(Concat(Noise(2f, quietNoiseAmplitude),
                                                           Noise(30f, loudNoiseAmplitude)));

            Assert.That(utterances.Count, Is.LessThanOrEqualTo(1));
            if (utterances.Count == 1)
            {
                // The utterance ends at the latest one window (plus one block, by which
                // the window moves on) and the end silence after the background got louder.
                float longestSeconds = UtteranceSegmenter.PreRollSeconds
                    + UtteranceSegmenter.NoiseWindowSeconds
                    + UtteranceSegmenter.NoiseWindowSeconds / UtteranceSegmenter.NoiseWindowBlocks
                    + UtteranceSegmenter.EndSilenceSeconds;
                Assert.That(utterances[0].Length, Is.LessThanOrEqualTo(Samples(longestSeconds)));
            }
            Assert.That(segmenter.NoiseLevel, Is.EqualTo(loudNoiseAmplitude / (float)Math.Sqrt(3)).Within(0.01f));
        }

        /// <summary>
        /// If the background gets quieter, the noise level follows right away.
        /// </summary>
        [Test]
        public void TestQuieterBackgroundIsTakenOver()
        {
            List<float[]> utterances = FeedInChunks(Concat(Noise(3f, loudNoiseAmplitude),
                                                           Noise(1f, quietNoiseAmplitude)));

            Assert.That(utterances, Is.Empty);
            Assert.That(segmenter.NoiseLevel, Is.EqualTo(quietNoiseAmplitude / (float)Math.Sqrt(3)).Within(0.001f));
        }

        /// <summary>
        /// After the background got louder and the noise level has followed, speech
        /// that is clearly louder than the new background is detected as before.
        /// </summary>
        [Test]
        public void TestSpeechAfterLouderBackground()
        {
            float[] samples = Concat(Noise(1f, quietNoiseAmplitude), Noise(8f, loudNoiseAmplitude));
            float[] speech = GatedTone(2f);
            int speechStart = Samples(5f);
            for (int i = 0; i < speech.Length; i++)
            {
                samples[speechStart + i] += speech[i];
            }

            List<float[]> utterances = FeedInChunks(samples);

            // The first utterance is the background getting louder, the second the speech.
            Assert.That(utterances.Count, Is.EqualTo(2));
            Assert.That(utterances[1].Length, Is.GreaterThanOrEqualTo(speech.Length));
        }

        /// <summary>
        /// The start of the speech is the position of its first speech frame,
        /// behind the pre-roll. Every fed sample is counted.
        /// </summary>
        [Test]
        public void TestSpeechStart()
        {
            float[] samples = Concat(Silence(0.5f), Tone(1f), Silence(2f));
            List<Utterance> utterances = FeedUtterancesInChunks(samples);

            Assert.That(utterances.Count, Is.EqualTo(1));
            Assert.That(utterances[0].SpeechStart, Is.EqualTo(Samples(0.5f)));
            Assert.That(utterances[0].SampleRate, Is.EqualTo(sampleRate));
            Assert.That(segmenter.SamplesFed, Is.EqualTo(samples.Length));
        }

        /// <summary>
        /// If an utterance is cut because it got too long, the following part
        /// starts right behind the cut.
        /// </summary>
        [Test]
        public void TestSpeechStartAfterCut()
        {
            List<Utterance> utterances = FeedUtterancesInChunks(Concat(Silence(0.5f), GatedTone(25f), Silence(2f)));

            Assert.That(utterances.Count, Is.EqualTo(2));
            Assert.That(utterances[0].SpeechStart, Is.EqualTo(Samples(0.5f)));
            // The first part begins with the pre-roll and is as long as allowed.
            int cut = Samples(0.5f) - Samples(UtteranceSegmenter.PreRollSeconds)
                + Samples(UtteranceSegmenter.MaxUtteranceSeconds);
            Assert.That(utterances[1].SpeechStart, Is.EqualTo(cut));
        }

        /// <summary>
        /// The start of the speech does not depend on how the samples are delivered,
        /// in particular not when samples piled up and are fed all at once.
        /// </summary>
        [Test]
        public void TestSpeechStartDoesNotDependOnChunks()
        {
            float[] samples = Concat(Silence(0.5f), Tone(1f), Silence(1.5f), Tone(1f), Silence(2f));
            List<Utterance> inChunks = FeedUtterancesInChunks(samples);

            segmenter = new UtteranceSegmenter(sampleRate);
            IReadOnlyList<Utterance> atOnce = segmenter.Feed(samples);

            Assert.That(inChunks.Count, Is.EqualTo(2));
            Assert.That(atOnce.Count, Is.EqualTo(2));
            Assert.That(inChunks[1].SpeechStart, Is.EqualTo(Samples(3f)));
            for (int i = 0; i < 2; i++)
            {
                Assert.That(atOnce[i].SpeechStart, Is.EqualTo(inChunks[i].SpeechStart), $"Utterance {i}.");
            }
        }

        /// <summary>
        /// <see cref="UtteranceSegmenter.Reset"/> discards the audio, but the discarded
        /// samples still count for the positions in the stream.
        /// </summary>
        [Test]
        public void TestSpeechStartAfterReset()
        {
            float[] beforeReset = Concat(Silence(0.5f), Tone(0.7f));
            Assert.That(FeedInChunks(beforeReset), Is.Empty);
            segmenter.Reset();

            List<Utterance> utterances = FeedUtterancesInChunks(Concat(Silence(0.5f), Tone(1f), Silence(2f)));

            Assert.That(utterances.Count, Is.EqualTo(1));
            Assert.That(utterances[0].SpeechStart, Is.EqualTo(beforeReset.Length + Samples(0.5f)));
        }

        #region Helpers
        /// <summary>
        /// Feeds <paramref name="samples"/> to the <see cref="segmenter"/> in chunks
        /// of <see cref="chunkSize"/>, as a microphone would deliver them.
        /// </summary>
        /// <param name="samples">The samples to be fed.</param>
        /// <returns>The samples of all utterances finished while feeding.</returns>
        private List<float[]> FeedInChunks(float[] samples)
        {
            return FeedUtterancesInChunks(samples).ConvertAll(utterance => utterance.Samples);
        }

        /// <summary>
        /// Like <see cref="FeedInChunks(float[])"/>, but returns the complete utterances.
        /// </summary>
        /// <param name="samples">The samples to be fed.</param>
        /// <returns>All utterances finished while feeding.</returns>
        private List<Utterance> FeedUtterancesInChunks(float[] samples)
        {
            List<Utterance> utterances = new();
            float[] chunk = new float[chunkSize];
            int position = 0;
            while (position < samples.Length)
            {
                int count = Math.Min(chunkSize, samples.Length - position);
                Array.Copy(samples, position, chunk, 0, count);
                utterances.AddRange(segmenter.Feed(chunk, count));
                position += count;
            }
            return utterances;
        }

        /// <summary>
        /// Returns the number of samples corresponding to <paramref name="seconds"/>.
        /// </summary>
        /// <param name="seconds">A duration in seconds.</param>
        /// <returns>The number of samples played in <paramref name="seconds"/>.</returns>
        private static int Samples(float seconds)
        {
            return (int)Math.Round(sampleRate * seconds);
        }

        /// <summary>
        /// Returns silence of the given duration.
        /// </summary>
        /// <param name="seconds">The duration in seconds.</param>
        /// <returns>Samples that are all zero.</returns>
        private static float[] Silence(float seconds)
        {
            return new float[Samples(seconds)];
        }

        /// <summary>
        /// Returns a sine tone of 440 Hz with <see cref="toneAmplitude"/>.
        /// </summary>
        /// <param name="seconds">The duration in seconds.</param>
        /// <returns>The samples of the tone.</returns>
        private static float[] Tone(float seconds)
        {
            float[] samples = new float[Samples(seconds)];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = toneAmplitude * (float)Math.Sin(2 * Math.PI * 440 * i / sampleRate);
            }
            return samples;
        }

        /// <summary>
        /// Returns a tone like <see cref="Tone(float)"/> that is interrupted by short
        /// breaks like real speech: every 0.5 seconds, it is silent for 0.06 seconds.
        /// The breaks are much shorter than <see cref="UtteranceSegmenter.EndSilenceSeconds"/>,
        /// but long enough to contain at least one complete silent frame.
        /// </summary>
        /// <param name="seconds">The duration in seconds. If it is a multiple of 0.5,
        /// the result ends with the tone, not with a break.</param>
        /// <returns>The samples of the interrupted tone.</returns>
        private static float[] GatedTone(float seconds)
        {
            float[] samples = Tone(seconds);
            int period = Samples(0.5f);
            int breakStart = Samples(0.4f);
            int breakEnd = Samples(0.46f);
            for (int i = 0; i < samples.Length; i++)
            {
                int positionInPeriod = i % period;
                if (positionInPeriod >= breakStart && positionInPeriod < breakEnd)
                {
                    samples[i] = 0;
                }
            }
            return samples;
        }

        /// <summary>
        /// Returns reproducible random noise.
        /// </summary>
        /// <param name="seconds">The duration in seconds.</param>
        /// <param name="amplitude">The largest absolute value of the samples.</param>
        /// <returns>The samples of the noise.</returns>
        private static float[] Noise(float seconds, float amplitude)
        {
            // Fixed seed so that the test is deterministic.
            Random random = new(42);
            float[] samples = new float[Samples(seconds)];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = amplitude * (float)(random.NextDouble() * 2 - 1);
            }
            return samples;
        }

        /// <summary>
        /// Returns the concatenation of the given <paramref name="parts"/>.
        /// </summary>
        /// <param name="parts">The sample arrays to be concatenated.</param>
        /// <returns>All samples of <paramref name="parts"/> in the given order.</returns>
        private static float[] Concat(params float[][] parts)
        {
            List<float> result = new();
            foreach (float[] part in parts)
            {
                result.AddRange(part);
            }
            return result.ToArray();
        }

        /// <summary>
        /// Returns the largest absolute value in the given range of <paramref name="samples"/>.
        /// </summary>
        /// <param name="samples">The samples to be searched.</param>
        /// <param name="start">The index of the first sample of the range.</param>
        /// <param name="count">The number of samples of the range.</param>
        /// <returns>The largest absolute sample value in the range.</returns>
        private static float LargestAmplitude(float[] samples, int start, int count)
        {
            float largest = 0;
            for (int i = start; i < start + count; i++)
            {
                largest = Math.Max(largest, Math.Abs(samples[i]));
            }
            return largest;
        }
        #endregion
    }
}
