using System;

namespace SEE.Tools.MeetingSecretary
{
    /// <summary>
    /// A ring buffer of audio samples that is written by an audio thread and
    /// read by Unity's main thread. If it is full, the oldest samples are dropped.
    ///
    /// All stored samples have the same sample rate and belong to one uninterrupted
    /// piece of audio. Whenever the audio is interrupted (the sample rate changes or
    /// <see cref="Clear"/> is called), the stored samples are removed and the
    /// generation is increased. The reader notices an interruption by a new generation.
    /// </summary>
    /// <remarks>The samples are kept in memory only. This class is thread safe.</remarks>
    public class TranscriptAudioBuffer
    {
        /// <summary>
        /// How many seconds of audio a buffer should be able to hold. This must be more
        /// than the longest time the main thread may be blocked, e.g., while loading a city.
        /// </summary>
        public const int DefaultSeconds = 30;

        /// <summary>
        /// The stored samples. The oldest one is at index <see cref="start"/>.
        /// </summary>
        private readonly float[] samples;

        /// <summary>
        /// Index of the oldest sample in <see cref="samples"/>.
        /// </summary>
        private int start;

        /// <summary>
        /// Number of samples currently stored.
        /// </summary>
        private int count;

        /// <summary>
        /// Backing field of <see cref="DroppedSamples"/>.
        /// </summary>
        private long droppedSamples;

        /// <summary>
        /// The sample rate (in Hz) of the stored samples.
        /// </summary>
        private int sampleRate;

        /// <summary>
        /// How often the audio was interrupted so far.
        /// </summary>
        private int generation;

        /// <summary>
        /// Protects all fields against concurrent access by the writing and the reading thread.
        /// </summary>
        private readonly object mutex = new();

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="capacity">The maximal number of samples that can be stored.</param>
        /// <param name="sampleRate">The sample rate (in Hz) assumed until the first samples are written.</param>
        /// <exception cref="ArgumentOutOfRangeException">If <paramref name="capacity"/> is not positive.</exception>
        public TranscriptAudioBuffer(int capacity, int sampleRate)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), "The capacity must be positive.");
            }
            samples = new float[capacity];
            this.sampleRate = sampleRate;
        }

        /// <summary>
        /// The maximal number of samples that can be stored.
        /// </summary>
        public int Capacity => samples.Length;

        /// <summary>
        /// The number of samples currently stored.
        /// </summary>
        public int Count
        {
            get
            {
                lock (mutex)
                {
                    return count;
                }
            }
        }

        /// <summary>
        /// The sample rate (in Hz) of the stored samples.
        /// </summary>
        public int SampleRate
        {
            get
            {
                lock (mutex)
                {
                    return sampleRate;
                }
            }
        }

        /// <summary>
        /// The total number of samples that were dropped because the buffer was full.
        /// </summary>
        public long DroppedSamples
        {
            get
            {
                lock (mutex)
                {
                    return droppedSamples;
                }
            }
        }

        /// <summary>
        /// Appends <paramref name="length"/> elements of <paramref name="source"/> starting
        /// at <paramref name="offset"/>. If there is not enough room, the oldest samples
        /// are dropped and counted in <see cref="DroppedSamples"/>.
        ///
        /// If <paramref name="sampleRate"/> differs from the rate of the stored samples,
        /// the audio is interrupted: the stored samples are removed first.
        /// </summary>
        /// <param name="source">The array containing the samples to be appended.</param>
        /// <param name="offset">The index of the first sample in <paramref name="source"/>.</param>
        /// <param name="length">The number of samples to be appended.</param>
        /// <param name="sampleRate">The sample rate (in Hz) of the samples to be appended.</param>
        public void Write(float[] source, int offset, int length, int sampleRate)
        {
            lock (mutex)
            {
                if (sampleRate != this.sampleRate)
                {
                    // Samples of different rates must not be mixed. This is done under
                    // the same lock as the writing, so that the reader never gets
                    // samples together with the rate of other samples.
                    start = 0;
                    count = 0;
                    this.sampleRate = sampleRate;
                    generation++;
                }

                if (length > samples.Length)
                {
                    // Only the newest samples fit at all.
                    int tooMany = length - samples.Length;
                    droppedSamples += tooMany;
                    offset += tooMany;
                    length = samples.Length;
                }

                int overflow = count + length - samples.Length;
                if (overflow > 0)
                {
                    start = (start + overflow) % samples.Length;
                    count -= overflow;
                    droppedSamples += overflow;
                }

                // The free space may be split by the end of the array.
                int end = (start + count) % samples.Length;
                int firstPart = Math.Min(length, samples.Length - end);
                Array.Copy(source, offset, samples, end, firstPart);
                Array.Copy(source, offset + firstPart, samples, 0, length - firstPart);
                count += length;
            }
        }

        /// <summary>
        /// Moves the oldest samples into <paramref name="destination"/>, at most as many
        /// as fit into it.
        /// </summary>
        /// <param name="destination">Where to store the samples.</param>
        /// <param name="sampleRate">The sample rate (in Hz) of the returned samples.</param>
        /// <param name="generation">How often the audio was interrupted so far. If this value
        /// differs from the one of the previous call, the returned samples do not continue
        /// the samples returned earlier.</param>
        /// <returns>The number of samples stored in <paramref name="destination"/>.</returns>
        public int Read(float[] destination, out int sampleRate, out int generation)
        {
            lock (mutex)
            {
                sampleRate = this.sampleRate;
                generation = this.generation;
                int length = Math.Min(count, destination.Length);

                // The stored samples may be split by the end of the array.
                int firstPart = Math.Min(length, samples.Length - start);
                Array.Copy(samples, start, destination, 0, firstPart);
                Array.Copy(samples, 0, destination, firstPart, length - firstPart);

                start = (start + length) % samples.Length;
                count -= length;
                return length;
            }
        }

        /// <summary>
        /// Removes all stored samples, because the audio was interrupted. They are
        /// not counted in <see cref="DroppedSamples"/>.
        /// </summary>
        public void Clear()
        {
            lock (mutex)
            {
                start = 0;
                count = 0;
                generation++;
            }
        }
    }
}
