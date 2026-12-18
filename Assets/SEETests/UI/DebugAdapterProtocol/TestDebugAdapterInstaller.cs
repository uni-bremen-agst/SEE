using NUnit.Framework;

namespace SEE.UI.DebugAdapterProtocol
{
    /// <summary>
    /// Unit tests for <see cref="DebugAdapterInstaller"/>: its consent dialog has a time limit,
    /// and the agent is told why nothing was installed.
    /// </summary>
    internal class TestDebugAdapterInstaller
    {
        /// <summary>
        /// The dialog waits for an answer only for a while: before, it waited for good and kept
        /// the agent's run dialogs waiting behind it.
        /// </summary>
        [Test]
        public void ConsentHasATimeLimit()
        {
            Assert.That(DebugAdapterInstaller.ConsentTimeoutSeconds, Is.InRange(10, 300));
        }

        /// <summary>The message says whether the user declined, did not answer, or the agent was stopped.</summary>
        [Test]
        public void MessageSaysWhyNothingWasInstalled()
        {
            Assert.That(DebugAdapterInstaller.NotInstalledMessage(false, false), Does.Contain("declined"));
            Assert.That(DebugAdapterInstaller.NotInstalledMessage(false, true),
                        Does.Contain($"did not answer within {DebugAdapterInstaller.ConsentTimeoutSeconds} s"));
            Assert.That(DebugAdapterInstaller.NotInstalledMessage(true, true), Does.Contain("Ask SEE was stopped"));
        }
    }
}
