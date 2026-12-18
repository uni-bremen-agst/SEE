using System;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SEE.UI.DebugAdapterProtocol
{
    /// <summary>
    /// Unit tests for <see cref="StartedAndLoadedGate"/>, which marks the code position in a new
    /// code window only after the window has started and its file has been loaded.
    /// </summary>
    internal class TestStartedAndLoadedGate
    {
        /// <summary>How often the action ran.</summary>
        private int runs;

        /// <summary>Whether the window still exists.</summary>
        private bool alive;

        /// <summary>The gate under test.</summary>
        private StartedAndLoadedGate gate;

        [SetUp]
        public void SetUp()
        {
            runs = 0;
            alive = true;
            gate = new StartedAndLoadedGate(() => runs++, () => alive);
        }

        /// <summary>The file is loaded before the window has started (e.g. a small file).</summary>
        [Test]
        public void RunsOnceLoadedThenStarted()
        {
            gate.Loaded();
            Assert.AreEqual(0, runs);
            Assert.IsTrue(gate.IsPending);

            gate.Started();
            Assert.AreEqual(1, runs);
            Assert.IsFalse(gate.IsPending);
        }

        /// <summary>
        /// The window starts while its file is still loading: this is the case in which the first
        /// stop was marked in the one-line placeholder and then lost.
        /// </summary>
        [Test]
        public void RunsOnceStartedThenLoaded()
        {
            gate.Started();
            Assert.AreEqual(0, runs);
            Assert.IsTrue(gate.IsPending);

            gate.Loaded();
            Assert.AreEqual(1, runs);
            Assert.IsFalse(gate.IsPending);
        }

        /// <summary>The action runs only once, even if the window starts or loads again.</summary>
        [Test]
        public void RunsOnlyOnce()
        {
            gate.Started();
            gate.Loaded();
            gate.Loaded();
            gate.Started();
            Assert.AreEqual(1, runs);
        }

        /// <summary>A window that is gone (e.g. its file could not be read) is not marked.</summary>
        [Test]
        public void DoesNotRunForDestroyedWindow()
        {
            gate.Started();
            alive = false;
            gate.Loaded();
            Assert.AreEqual(0, runs);
            Assert.IsFalse(gate.IsPending);

            alive = true;
            gate.Loaded();
            Assert.AreEqual(0, runs);
        }

        /// <summary>
        /// Loading the file fails for a reason the code window does not handle (e.g. no access):
        /// the gate must open all the same, or it stays pending and no later stop is marked in
        /// the window. The exception is passed on.
        /// </summary>
        [Test]
        public void OpensAlsoIfLoadingFails()
        {
            gate.Started();
            bool settled = false;
            UniTask task = gate.LoadedAfterAsync(() => UniTask.FromException(new UnauthorizedAccessException("no access")),
                                                 () => { settled = true; return UniTask.CompletedTask; });
            Assert.Throws<UnauthorizedAccessException>(() => task.GetAwaiter().GetResult());
            Assert.IsTrue(settled);
            Assert.IsFalse(gate.IsPending);
            Assert.AreEqual(1, runs);
        }

        /// <summary>After a successful load, the gate opens once the settling step has ended.</summary>
        [Test]
        public void OpensAfterLoadingAndSettling()
        {
            gate.Started();
            UniTaskCompletionSource settling = new();
            UniTask task = gate.LoadedAfterAsync(() => UniTask.CompletedTask, () => settling.Task);
            Assert.IsTrue(gate.IsPending);
            settling.TrySetResult();
            task.GetAwaiter().GetResult();
            Assert.IsFalse(gate.IsPending);
            Assert.AreEqual(1, runs);
        }
    }
}
