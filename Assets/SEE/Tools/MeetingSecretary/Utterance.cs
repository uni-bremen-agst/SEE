namespace SEE.Tools.MeetingSecretary
{
    /// <summary>
    /// A piece of speech cut out of the microphone audio by <see cref="UtteranceSegmenter"/>.
    /// It cannot be changed after it was created.
    /// </summary>
    public sealed class Utterance
    {
        /// <summary>
        /// The mono samples: the pre-roll (if any), the speech, and the silence that ended it.
        /// </summary>
        public float[] Samples { get; }

        /// <summary>
        /// The sample rate (in Hz) of <see cref="Samples"/>.
        /// </summary>
        public int SampleRate { get; }

        /// <summary>
        /// The position of the first sample of the speech (that is, behind the pre-roll)
        /// in the stream fed to the segmenter, counted as in <see cref="UtteranceSegmenter.SamplesFed"/>.
        /// If an utterance was cut because it got too long, this is the position of the
        /// first sample behind the cut for the following part.
        /// </summary>
        public long SpeechStart { get; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="samples">The mono samples of the utterance.</param>
        /// <param name="sampleRate">The sample rate (in Hz) of <paramref name="samples"/>.</param>
        /// <param name="speechStart">The position of the first sample of the speech in the stream.</param>
        public Utterance(float[] samples, int sampleRate, long speechStart)
        {
            Samples = samples;
            SampleRate = sampleRate;
            SpeechStart = speechStart;
        }
    }
}
