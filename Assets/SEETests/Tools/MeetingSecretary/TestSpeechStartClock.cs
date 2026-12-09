using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace SEE.Tools.MeetingSecretary
{
    /// <summary>
    /// Tests for <see cref="SpeechStartClock"/> together with <see cref="UtteranceSegmenter"/>.
    /// </summary>
    internal class TestSpeechStartClock
    {
        /// <summary>
        /// The sample rate used unless a test says otherwise (in Hz).
        /// </summary>
        private const int sampleRate = 16000;

        /// <summary>
        /// The number of samples read at once, as in <see cref="VoiceChatTranscriber"/>.
        /// </summary>
        private const int chunkSize = 16384;

        /// <summary>
        /// The time at which the last sample of a reading is read.
        /// </summary>
        private static readonly DateTime now = new(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc);

        /// <summary>
        /// The clock under test.
        /// </summary>
        private SpeechStartClock clock;

        [SetUp]
        public void SetUp()
        {
            clock = new SpeechStartClock();
        }

        /// <summary>
        /// If audio piled up while the application was busy and is read at once,
        /// the speech is dated to when it was spoken, not to when it was read.
        /// </summary>
        [Test]
        public void TestBacklog()
        {
            UtteranceSegmenter segmenter = new(sampleRate);
            // 15 seconds read in one frame; the speech began 6 seconds before the end.
            Feed(segmenter, Concat(Silence(9f), Tone(1f), Silence(5f)));

            IReadOnlyList<(Utterance Utterance, DateTime SpokenAt)> result = clock.EndReading(now);

            Assert.That(result.Count, Is.EqualTo(1));
            AssertTime(result[0].SpokenAt, now - TimeSpan.FromSeconds(6));
        }

        /// <summary>
        /// Several utterances finished in one reading are each dated on their own,
        /// in the order in which they were spoken.
        /// </summary>
        [Test]
        public void TestSeveralUtterancesInOneReading()
        {
            UtteranceSegmenter segmenter = new(sampleRate);
            // 6 seconds; the speech begins at 0.5 and at 3 seconds.
            Feed(segmenter, Concat(Silence(0.5f), Tone(1f), Silence(1.5f), Tone(1f), Silence(2f)));

            IReadOnlyList<(Utterance Utterance, DateTime SpokenAt)> result = clock.EndReading(now);

            Assert.That(result.Count, Is.EqualTo(2));
            AssertTime(result[0].SpokenAt, now - TimeSpan.FromSeconds(5.5));
            AssertTime(result[1].SpokenAt, now - TimeSpan.FromSeconds(3));
        }

        /// <summary>
        /// If the segmenter is replaced in the middle of a reading because the sample
        /// rate changed, the utterances of both segmenters are dated correctly.
        /// </summary>
        [Test]
        public void TestSampleRateChangeInOneReading()
        {
            // 2.5 seconds at 48 kHz, then 2.5 seconds at 16 kHz; the speech begins
            // at 0.5 and at 3 seconds of the 5 seconds read.
            Feed(new UtteranceSegmenter(48000), Concat(Silence(0.5f, 48000), Tone(1f, 48000), Silence(1f, 48000)));
            Feed(new UtteranceSegmenter(sampleRate), Concat(Silence(0.5f), Tone(1f), Silence(1f)));

            IReadOnlyList<(Utterance Utterance, DateTime SpokenAt)> result = clock.EndReading(now);

            Assert.That(result.Count, Is.EqualTo(2));
            Assert.That(result[0].Utterance.SampleRate, Is.EqualTo(48000));
            AssertTime(result[0].SpokenAt, now - TimeSpan.FromSeconds(4.5));
            Assert.That(result[1].Utterance.SampleRate, Is.EqualTo(sampleRate));
            AssertTime(result[1].SpokenAt, now - TimeSpan.FromSeconds(2));
        }

        /// <summary>
        /// An utterance whose speech began in an earlier reading is dated correctly,
        /// and each reading starts afresh.
        /// </summary>
        [Test]
        public void TestSpeechBeganInEarlierReading()
        {
            UtteranceSegmenter segmenter = new(sampleRate);
            Feed(segmenter, Concat(Silence(0.5f), Tone(1f)));
            Assert.That(clock.EndReading(now - TimeSpan.FromSeconds(10)), Is.Empty);

            // The speech began 1 second before the end of the first reading,
            // hence 3 seconds before the end of this one.
            Feed(segmenter, Silence(2f));
            IReadOnlyList<(Utterance Utterance, DateTime SpokenAt)> result = clock.EndReading(now);

            Assert.That(result.Count, Is.EqualTo(1));
            AssertTime(result[0].SpokenAt, now - TimeSpan.FromSeconds(3));
        }

        /// <summary>
        /// If no utterance was finished, nothing is returned.
        /// </summary>
        [Test]
        public void TestNothingFinished()
        {
            Feed(new UtteranceSegmenter(sampleRate), Silence(2f));
            Assert.That(clock.EndReading(now), Is.Empty);
        }

        #region Helpers
        /// <summary>
        /// Feeds <paramref name="samples"/> in chunks of <see cref="chunkSize"/> to
        /// <paramref name="segmenter"/> and tells the <see cref="clock"/>.
        /// </summary>
        /// <param name="segmenter">The segmenter to be fed.</param>
        /// <param name="samples">The samples to be fed.</param>
        private void Feed(UtteranceSegmenter segmenter, float[] samples)
        {
            float[] chunk = new float[chunkSize];
            for (int position = 0; position < samples.Length; position += chunkSize)
            {
                int count = Math.Min(chunkSize, samples.Length - position);
                Array.Copy(samples, position, chunk, 0, count);
                clock.Fed(segmenter, count, segmenter.Feed(chunk, count));
            }
        }

        /// <summary>
        /// Asserts that <paramref name="actual"/> equals <paramref name="expected"/>
        /// up to rounding.
        /// </summary>
        /// <param name="actual">The time determined by the clock.</param>
        /// <param name="expected">The expected time.</param>
        private static void AssertTime(DateTime actual, DateTime expected)
        {
            Assert.That((actual - expected).Duration(), Is.LessThan(TimeSpan.FromMilliseconds(1)),
                        $"Expected {expected:HH:mm:ss.fff}, but was {actual:HH:mm:ss.fff}.");
        }

        /// <summary>
        /// Returns the number of samples corresponding to <paramref name="seconds"/>.
        /// </summary>
        /// <param name="seconds">A duration in seconds.</param>
        /// <param name="rate">The sample rate in Hz.</param>
        /// <returns>The number of samples played in <paramref name="seconds"/>.</returns>
        private static int Samples(float seconds, int rate)
        {
            return (int)Math.Round(rate * seconds);
        }

        /// <summary>
        /// Returns silence of the given duration.
        /// </summary>
        /// <param name="seconds">The duration in seconds.</param>
        /// <param name="rate">The sample rate in Hz.</param>
        /// <returns>Samples that are all zero.</returns>
        private static float[] Silence(float seconds, int rate = sampleRate)
        {
            return new float[Samples(seconds, rate)];
        }

        /// <summary>
        /// Returns a loud sine tone of 440 Hz standing in for speech.
        /// </summary>
        /// <param name="seconds">The duration in seconds.</param>
        /// <param name="rate">The sample rate in Hz.</param>
        /// <returns>The samples of the tone.</returns>
        private static float[] Tone(float seconds, int rate = sampleRate)
        {
            float[] samples = new float[Samples(seconds, rate)];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = 0.5f * (float)Math.Sin(2 * Math.PI * 440 * i / rate);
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
        #endregion
    }
}
