using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace SEE.Tools.MeetingSecretary
{
    /// <summary>
    /// Tests for <see cref="TranscriptLog"/>.
    /// </summary>
    internal class TestTranscriptLog
    {
        /// <summary>
        /// The entries reported by <see cref="TranscriptLog.OnEntryAdded"/>.
        /// </summary>
        private readonly List<TranscriptEntry> reported = new();

        [SetUp]
        public void SetUp()
        {
            TranscriptLog.Clear();
            reported.Clear();
            TranscriptLog.OnEntryAdded += Report;
        }

        [TearDown]
        public void TearDown()
        {
            TranscriptLog.OnEntryAdded -= Report;
            TranscriptLog.Clear();
        }

        /// <summary>
        /// The transcript is empty at the beginning.
        /// </summary>
        [Test]
        public void TestEmpty()
        {
            Assert.That(TranscriptLog.Entries, Is.Empty);
        }

        /// <summary>
        /// Entries are kept in the order in which they were added.
        /// </summary>
        [Test]
        public void TestAddKeepsOrder()
        {
            TranscriptEntry first = NewEntry("Steve", "One.");
            TranscriptEntry second = NewEntry("Anna", "Two.");
            TranscriptEntry third = NewEntry("Steve", "Three.");

            TranscriptLog.Add(first);
            TranscriptLog.Add(second);
            TranscriptLog.Add(third);

            Assert.That(TranscriptLog.Entries, Is.EqualTo(new[] { first, second, third }));
        }

        /// <summary>
        /// <see cref="TranscriptLog.OnEntryAdded"/> is raised once for each added entry.
        /// </summary>
        [Test]
        public void TestAddRaisesEvent()
        {
            TranscriptEntry first = NewEntry("Steve", "One.");
            TranscriptEntry second = NewEntry("Anna", "Two.");

            TranscriptLog.Add(first);
            Assert.That(reported, Is.EqualTo(new[] { first }));

            TranscriptLog.Add(second);
            Assert.That(reported, Is.EqualTo(new[] { first, second }));
        }

        /// <summary>
        /// Null cannot be added.
        /// </summary>
        [Test]
        public void TestAddNull()
        {
            Assert.Throws<ArgumentNullException>(() => TranscriptLog.Add(null));
            Assert.That(TranscriptLog.Entries, Is.Empty);
            Assert.That(reported, Is.Empty);
        }

        /// <summary>
        /// <see cref="TranscriptLog.Clear"/> removes all entries; new ones can be added afterwards.
        /// </summary>
        [Test]
        public void TestClear()
        {
            TranscriptLog.Add(NewEntry("Steve", "One."));
            TranscriptLog.Add(NewEntry("Anna", "Two."));

            TranscriptLog.Clear();
            Assert.That(TranscriptLog.Entries, Is.Empty);

            TranscriptEntry third = NewEntry("Steve", "Three.");
            TranscriptLog.Add(third);
            Assert.That(TranscriptLog.Entries, Is.EqualTo(new[] { third }));
        }

        /// <summary>
        /// The transcript is cleared when the network session ends, so that it is not
        /// kept after the meeting. The end is reported once, although a host stops both
        /// as a server and as a client.
        /// </summary>
        [Test]
        public void TestClearedWhenSessionEnds()
        {
            int ends = 0;
            void CountEnd() => ends++;
            SEE.Net.Network.OnSessionEnded += CountEnd;
            try
            {
                SEE.Net.Network.NotifySessionStarting();
                TranscriptLog.Add(NewEntry("Steve", "One."));

                SEE.Net.Network.OnLocalNetworkStopped(true); // the host stops as a server
                SEE.Net.Network.OnLocalNetworkStopped(true); // and as a client

                Assert.That(TranscriptLog.Entries, Is.Empty);
                Assert.That(ends, Is.EqualTo(1));
            }
            finally
            {
                SEE.Net.Network.OnSessionEnded -= CountEnd;
            }
        }

        /// <summary>
        /// <see cref="TranscriptLog.Reset"/> removes all entries and all those registered
        /// for <see cref="TranscriptLog.OnEntryAdded"/>; new entries can be added afterwards.
        /// </summary>
        [Test]
        public void TestReset()
        {
            TranscriptEntry first = NewEntry("Steve", "One.");
            TranscriptLog.Add(first);
            Assert.That(reported, Is.EqualTo(new[] { first }));

            TranscriptLog.Reset();
            Assert.That(TranscriptLog.Entries, Is.Empty);

            TranscriptEntry second = NewEntry("Anna", "Two.");
            TranscriptLog.Add(second);
            Assert.That(TranscriptLog.Entries, Is.EqualTo(new[] { second }));
            // This test is no longer registered, so the second entry was not reported.
            Assert.That(reported, Is.EqualTo(new[] { first }));
        }

        /// <summary>
        /// Stores <paramref name="entry"/> in <see cref="reported"/>.
        /// </summary>
        /// <param name="entry">The entry reported by the transcript.</param>
        private void Report(TranscriptEntry entry)
        {
            reported.Add(entry);
        }

        /// <summary>
        /// Returns a new speech entry.
        /// </summary>
        /// <param name="speaker">The name of the speaker.</param>
        /// <param name="text">What the speaker said.</param>
        /// <returns>The new entry.</returns>
        private static TranscriptEntry NewEntry(string speaker, string text)
        {
            return new TranscriptEntry(speaker, text, DateTime.UtcNow, TranscriptEntryKind.Speech);
        }
    }
}
