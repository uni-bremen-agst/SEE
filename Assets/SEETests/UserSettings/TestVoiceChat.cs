using NUnit.Framework;

/// <summary>
/// Persistent user settings and their tests.
/// </summary>
namespace SEE.UserSettings
{
    /// <summary>
    /// Checks microphone selection without recording audio or requiring physical devices.
    /// </summary>
    internal class TestVoiceChat
    {
        /// <summary>
        /// Resolves an available selection and preserves the system-default sentinel.
        /// </summary>
        /// <param name="selected">The requested device, which may be null.</param>
        /// <param name="expected">The expected device, or null for the system default.</param>
        [TestCase(null, null)]
        [TestCase("", null)]
        [TestCase("Missing microphone", null)]
        [TestCase("Second microphone", "Second microphone")]
        public void ResolvesMicrophoneDevice(string selected, string expected)
        {
            Assert.That(VoiceChat.ResolveMicrophoneDevice(selected, new[] { "First microphone", "Second microphone" }),
                Is.EqualTo(expected));
        }

        /// <summary>
        /// Falls back to the default sentinel when no devices are available.
        /// </summary>
        [Test]
        public void HandlesMissingDevices()
        {
            Assert.That(VoiceChat.ResolveMicrophoneDevice("Removed microphone", System.Array.Empty<string>()), Is.Null);
        }
    }
}
