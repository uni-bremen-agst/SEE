using NUnit.Framework;

namespace SEE.Tools.MeetingSecretary
{
    /// <summary>
    /// Tests for <see cref="WhisperModelStore"/>.
    /// </summary>
    /// <remarks>Files in <see cref="WhisperModelStore.Folder"/> are neither created nor
    /// deleted, because it holds the models of the user running the tests.</remarks>
    internal class TestWhisperModelStore
    {
        /// <summary>
        /// Names that are invalid or not supported are never downloaded; the user is
        /// told that they are not supported instead.
        /// </summary>
        [TestCase(null)]
        [TestCase("")]
        [TestCase("../ggml-small-q5_1.bin")]
        [TestCase("unknown-model.bin")]
        public void TestUnsupportedModelNeedsNoDownload(string fileName)
        {
            Assert.That(WhisperModelStore.NeedsDownload(fileName), Is.False);
        }
    }
}
