using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;

namespace SEE.Tools.MeetingSecretary
{
    /// <summary>
    /// Tests for <see cref="TranscriptAudioBuffer"/>.
    /// </summary>
    internal class TestTranscriptAudioBuffer
    {
        /// <summary>
        /// The sample rate (in Hz) used unless a test changes it.
        /// </summary>
        private const int rate = 48000;

        /// <summary>
        /// What was written is read in the same order.
        /// </summary>
        [Test]
        public void TestWriteThenRead()
        {
            TranscriptAudioBuffer buffer = new(10, rate);
            buffer.Write(new float[] { 1, 2, 3 }, 0, 3, rate);
            Assert.That(buffer.Count, Is.EqualTo(3));

            float[] destination = new float[10];
            Assert.That(buffer.Read(destination, out _, out _), Is.EqualTo(3));
            Assert.That(Take(destination, 3), Is.EqualTo(new float[] { 1, 2, 3 }));
            Assert.That(buffer.Count, Is.EqualTo(0));
            Assert.That(buffer.DroppedSamples, Is.EqualTo(0));
        }

        /// <summary>
        /// Only the requested part of the source array is written.
        /// </summary>
        [Test]
        public void TestWriteWithOffset()
        {
            TranscriptAudioBuffer buffer = new(10, rate);
            buffer.Write(new float[] { 1, 2, 3, 4, 5 }, 1, 3, rate);

            float[] destination = new float[10];
            Assert.That(buffer.Read(destination, out _, out _), Is.EqualTo(3));
            Assert.That(Take(destination, 3), Is.EqualTo(new float[] { 2, 3, 4 }));
        }

        /// <summary>
        /// Reading from an empty buffer yields nothing.
        /// </summary>
        [Test]
        public void TestReadEmpty()
        {
            TranscriptAudioBuffer buffer = new(10, rate);
            Assert.That(buffer.Read(new float[10], out _, out _), Is.EqualTo(0));
        }

        /// <summary>
        /// If the destination is too small, the rest is returned by the next read.
        /// </summary>
        [Test]
        public void TestReadInParts()
        {
            TranscriptAudioBuffer buffer = new(10, rate);
            buffer.Write(new float[] { 1, 2, 3, 4, 5 }, 0, 5, rate);

            float[] destination = new float[3];
            Assert.That(buffer.Read(destination, out _, out _), Is.EqualTo(3));
            Assert.That(destination, Is.EqualTo(new float[] { 1, 2, 3 }));
            Assert.That(buffer.Read(destination, out _, out _), Is.EqualTo(2));
            Assert.That(Take(destination, 2), Is.EqualTo(new float[] { 4, 5 }));
        }

        /// <summary>
        /// Samples written across the end of the internal array are read correctly.
        /// </summary>
        [Test]
        public void TestWrapAround()
        {
            TranscriptAudioBuffer buffer = new(5, rate);
            float[] destination = new float[5];

            // Move the start of the stored samples close to the end of the array.
            buffer.Write(new float[] { 1, 2, 3, 4 }, 0, 4, rate);
            Assert.That(buffer.Read(destination, out _, out _), Is.EqualTo(4));

            buffer.Write(new float[] { 5, 6, 7 }, 0, 3, rate);
            Assert.That(buffer.Read(destination, out _, out _), Is.EqualTo(3));
            Assert.That(Take(destination, 3), Is.EqualTo(new float[] { 5, 6, 7 }));
            Assert.That(buffer.DroppedSamples, Is.EqualTo(0));
        }

        /// <summary>
        /// If the buffer is full, the oldest samples are dropped and counted.
        /// </summary>
        [Test]
        public void TestOverflowDropsOldest()
        {
            TranscriptAudioBuffer buffer = new(5, rate);
            buffer.Write(new float[] { 1, 2, 3, 4 }, 0, 4, rate);
            buffer.Write(new float[] { 5, 6, 7 }, 0, 3, rate);

            Assert.That(buffer.Count, Is.EqualTo(5));
            Assert.That(buffer.DroppedSamples, Is.EqualTo(2));

            float[] destination = new float[5];
            Assert.That(buffer.Read(destination, out _, out _), Is.EqualTo(5));
            Assert.That(destination, Is.EqualTo(new float[] { 3, 4, 5, 6, 7 }));
        }

        /// <summary>
        /// If more samples are written at once than the buffer can hold,
        /// only the newest ones are kept.
        /// </summary>
        [Test]
        public void TestWriteMoreThanCapacity()
        {
            TranscriptAudioBuffer buffer = new(3, rate);
            buffer.Write(new float[] { 9 }, 0, 1, rate);
            buffer.Write(new float[] { 1, 2, 3, 4, 5 }, 0, 5, rate);

            // Dropped: the one stored sample and the two oldest of the second write.
            Assert.That(buffer.DroppedSamples, Is.EqualTo(3));

            float[] destination = new float[3];
            Assert.That(buffer.Read(destination, out _, out _), Is.EqualTo(3));
            Assert.That(destination, Is.EqualTo(new float[] { 3, 4, 5 }));
        }

        /// <summary>
        /// <see cref="TranscriptAudioBuffer.Clear"/> removes all samples without
        /// counting them as dropped.
        /// </summary>
        [Test]
        public void TestClear()
        {
            TranscriptAudioBuffer buffer = new(5, rate);
            buffer.Write(new float[] { 1, 2, 3 }, 0, 3, rate);
            buffer.Clear();

            Assert.That(buffer.Count, Is.EqualTo(0));
            Assert.That(buffer.DroppedSamples, Is.EqualTo(0));
            Assert.That(buffer.Read(new float[5], out _, out _), Is.EqualTo(0));

            // The buffer still works after it was cleared.
            buffer.Write(new float[] { 4, 5 }, 0, 2, rate);
            float[] destination = new float[5];
            Assert.That(buffer.Read(destination, out _, out _), Is.EqualTo(2));
            Assert.That(Take(destination, 2), Is.EqualTo(new float[] { 4, 5 }));
        }

        /// <summary>
        /// As long as the audio is not interrupted, the sample rate and the
        /// generation stay the same.
        /// </summary>
        [Test]
        public void TestGenerationWithoutInterruption()
        {
            TranscriptAudioBuffer buffer = new(10, rate);
            float[] destination = new float[10];
            buffer.Read(destination, out int firstRate, out int firstGeneration);
            Assert.That(firstRate, Is.EqualTo(rate));

            buffer.Write(new float[] { 1, 2 }, 0, 2, rate);
            buffer.Write(new float[] { 3 }, 0, 1, rate);
            Assert.That(buffer.Read(destination, out int sampleRate, out int generation), Is.EqualTo(3));
            Assert.That(sampleRate, Is.EqualTo(rate));
            Assert.That(generation, Is.EqualTo(firstGeneration));
        }

        /// <summary>
        /// If samples of another rate are written, the samples stored before are
        /// removed, and the new rate and a new generation are returned together
        /// with the new samples.
        /// </summary>
        [Test]
        public void TestSampleRateChange()
        {
            const int newRate = 16000;
            TranscriptAudioBuffer buffer = new(10, rate);
            float[] destination = new float[10];
            buffer.Read(destination, out _, out int firstGeneration);

            buffer.Write(new float[] { 1, 2, 3 }, 0, 3, rate);
            buffer.Write(new float[] { 4, 5 }, 0, 2, newRate);

            Assert.That(buffer.SampleRate, Is.EqualTo(newRate));
            Assert.That(buffer.Read(destination, out int sampleRate, out int generation), Is.EqualTo(2));
            Assert.That(Take(destination, 2), Is.EqualTo(new float[] { 4, 5 }));
            Assert.That(sampleRate, Is.EqualTo(newRate));
            Assert.That(generation, Is.Not.EqualTo(firstGeneration));
            // Removed samples are not counted as dropped.
            Assert.That(buffer.DroppedSamples, Is.EqualTo(0));

            // Further samples of the new rate do not interrupt the audio again.
            buffer.Write(new float[] { 6 }, 0, 1, newRate);
            Assert.That(buffer.Read(destination, out sampleRate, out int nextGeneration), Is.EqualTo(1));
            Assert.That(sampleRate, Is.EqualTo(newRate));
            Assert.That(nextGeneration, Is.EqualTo(generation));
        }

        /// <summary>
        /// <see cref="TranscriptAudioBuffer.Clear"/> interrupts the audio: the samples
        /// stored before are removed and a new generation is returned, while the
        /// sample rate stays the same.
        /// </summary>
        [Test]
        public void TestClearStartsNewGeneration()
        {
            TranscriptAudioBuffer buffer = new(10, rate);
            float[] destination = new float[10];
            buffer.Write(new float[] { 1, 2, 3 }, 0, 3, rate);
            Assert.That(buffer.Read(destination, out _, out int firstGeneration), Is.EqualTo(3));

            buffer.Write(new float[] { 4, 5 }, 0, 2, rate);
            buffer.Clear();
            buffer.Write(new float[] { 6, 7 }, 0, 2, rate);

            Assert.That(buffer.Read(destination, out int sampleRate, out int generation), Is.EqualTo(2));
            Assert.That(Take(destination, 2), Is.EqualTo(new float[] { 6, 7 }));
            Assert.That(sampleRate, Is.EqualTo(rate));
            Assert.That(generation, Is.Not.EqualTo(firstGeneration));
        }

        /// <summary>
        /// One thread writes while this thread reads. If the buffer is large enough,
        /// every sample arrives exactly once and in order.
        /// </summary>
        [Test]
        public void TestWriterThread()
        {
            const int chunkSize = 480;
            const int chunks = 400;
            const int total = chunks * chunkSize;
            TranscriptAudioBuffer buffer = new(total, rate);

            Thread writer = new(() =>
            {
                float[] chunk = new float[chunkSize];
                for (int c = 0; c < chunks; c++)
                {
                    // The samples are the numbers 0, 1, 2, ... so that their order can be checked.
                    for (int i = 0; i < chunkSize; i++)
                    {
                        chunk[i] = (float)c * chunkSize + i;
                    }
                    buffer.Write(chunk, 0, chunkSize, rate);
                }
            });
            writer.Start();

            float[] destination = new float[1000];
            int received = 0;
            // The writer is checked first: once it has finished, the count is final.
            while (writer.IsAlive || buffer.Count > 0)
            {
                int count = buffer.Read(destination, out _, out _);
                for (int i = 0; i < count; i++)
                {
                    Assert.AreEqual(received + i, destination[i], 0.001f, "Samples must arrive exactly once and in order.");
                }
                received += count;
            }
            writer.Join();

            Assert.That(received, Is.EqualTo(total));
            Assert.That(buffer.DroppedSamples, Is.EqualTo(0));
        }

        /// <summary>
        /// Returns the first <paramref name="count"/> elements of <paramref name="array"/>.
        /// </summary>
        /// <param name="array">The array whose first elements are requested.</param>
        /// <param name="count">The number of elements to return.</param>
        /// <returns>The first <paramref name="count"/> elements.</returns>
        private static float[] Take(float[] array, int count)
        {
            List<float> result = new();
            for (int i = 0; i < count; i++)
            {
                result.Add(array[i]);
            }
            return result.ToArray();
        }
    }
}
