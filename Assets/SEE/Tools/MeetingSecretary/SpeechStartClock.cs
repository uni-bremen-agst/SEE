using System;
using System.Collections.Generic;

namespace SEE.Tools.MeetingSecretary
{
    /// <summary>
    /// Determines when the speech of each utterance began, as a point in time.
    ///
    /// The microphone audio is read once per frame until nothing is left, in one or
    /// more chunks, each of which is fed to an <see cref="UtteranceSegmenter"/>. Hence,
    /// the last sample read in a frame was recorded just now, even if samples piled up
    /// because the application was busy. From there, the clock counts back to the
    /// first speech sample of each utterance finished in the frame.
    ///
    /// Usage: after feeding each chunk, call <see cref="Fed"/>; at the end of the
    /// frame, call <see cref="EndReading"/> once.
    /// </summary>
    /// <remarks>Not thread safe. The precision is limited by the latency of the voice
    /// chat, that is, the time between the recording of a sample and its delivery.</remarks>
    public class SpeechStartClock
    {
        /// <summary>
        /// The utterances finished in the current reading, each with the time at which
        /// its speech began, in seconds counted from the first sample of this reading.
        /// Negative if the speech began in an earlier reading.
        /// </summary>
        private readonly List<(Utterance utterance, double start)> finished = new();

        /// <summary>
        /// The duration (in seconds) of all samples fed in the current reading.
        /// </summary>
        private double secondsRead;

        /// <summary>
        /// Records that <paramref name="count"/> samples were just fed to <paramref name="segmenter"/>,
        /// which returned <paramref name="utterances"/>.
        /// </summary>
        /// <param name="segmenter">The segmenter the samples were fed to. It may be a
        /// different one for each chunk, e.g., if the sample rate changed.</param>
        /// <param name="count">The number of samples fed.</param>
        /// <param name="utterances">The utterances returned by <see cref="UtteranceSegmenter.Feed(float[], int)"/>.</param>
        /// <exception cref="ArgumentNullException">If <paramref name="segmenter"/> or
        /// <paramref name="utterances"/> is null.</exception>
        public void Fed(UtteranceSegmenter segmenter, int count, IReadOnlyList<Utterance> utterances)
        {
            if (segmenter == null)
            {
                throw new ArgumentNullException(nameof(segmenter));
            }
            if (utterances == null)
            {
                throw new ArgumentNullException(nameof(utterances));
            }

            secondsRead += count / (double)segmenter.SampleRate;
            foreach (Utterance utterance in utterances)
            {
                // The last sample fed is the one at the end of secondsRead.
                long samplesSinceStart = segmenter.SamplesFed - utterance.SpeechStart;
                finished.Add((utterance, secondsRead - samplesSinceStart / (double)utterance.SampleRate));
            }
        }

        /// <summary>
        /// Ends the current reading and returns the utterances finished in it, each with
        /// the time at which its speech began. The next call of <see cref="Fed"/> starts
        /// a new reading.
        /// </summary>
        /// <param name="now">The time at which the last sample of this reading was read.</param>
        /// <returns>The finished utterances in the order in which they were spoken, each
        /// with the time at which its speech began; empty if there is none.</returns>
        public IReadOnlyList<(Utterance Utterance, DateTime SpokenAt)> EndReading(DateTime now)
        {
            List<(Utterance, DateTime)> result = new(finished.Count);
            foreach ((Utterance utterance, double start) in finished)
            {
                result.Add((utterance, now - ToTimeSpan(secondsRead - start)));
            }
            finished.Clear();
            secondsRead = 0;
            return result;
        }

        /// <summary>
        /// Returns <paramref name="seconds"/> as a <see cref="TimeSpan"/>.
        /// </summary>
        /// <remarks><see cref="TimeSpan.FromSeconds(double)"/> is not used, because some
        /// runtimes round it to whole milliseconds.</remarks>
        /// <param name="seconds">A duration in seconds.</param>
        /// <returns>The duration as a <see cref="TimeSpan"/>, precise to one tick.</returns>
        private static TimeSpan ToTimeSpan(double seconds)
        {
            return TimeSpan.FromTicks((long)Math.Round(seconds * TimeSpan.TicksPerSecond));
        }
    }
}
