using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.TestTools;
using SEE.GraphElementRefs;
using SEE.Graphs;
using SEE.Net.Actions;
using SEE.Utils;

namespace SEE.UI.Window
{
    /// <summary>
    /// Tests the synchronization of a <see cref="WindowSpace"/> with other players, that is,
    /// its serialization by <see cref="SyncWindowSpaceAction"/> and its re-creation by the receiver.
    /// </summary>
    /// <remarks>All windows are attached to inactive game objects. Hence, they are never started
    /// and no user interface is needed.</remarks>
    internal class TestWindowSpaceSynchronization
    {
        /// <summary>
        /// Title of the code window that is shared.
        /// </summary>
        private const string codeWindowTitle = "Shared.cs";

        /// <summary>
        /// Maximum number of frames a code window may need to load its file.
        /// </summary>
        private const int maximumLoadingFrames = 600;

        /// <summary>
        /// Temporary directory containing the source code of both players.
        /// It exists only if <see cref="CreateSourceFile"/> was called.
        /// </summary>
        private string sourceRoot;

        /// <summary>
        /// Game object providing the <see cref="NetworkManager"/> required for constructing network actions.
        /// </summary>
        private GameObject networkManagerObject;

        /// <summary>
        /// Game object holding the window space and windows of the sending player.
        /// </summary>
        private GameObject sender;

        /// <summary>
        /// Game object holding the window space and windows of the receiving player.
        /// </summary>
        private GameObject receiver;

        /// <summary>
        /// The window space of the sending player.
        /// </summary>
        private WindowSpace sentSpace;

        /// <summary>
        /// Creates the network manager, the (inactive) game objects of both players, and
        /// the sender's empty window space.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            networkManagerObject = new GameObject("NetworkManager");
            networkManagerObject.AddComponent<NetworkManager>();

            sender = new GameObject("Sender");
            sender.SetActive(false);
            sentSpace = sender.AddComponent<WindowSpace>();

            receiver = new GameObject("Receiver");
            receiver.SetActive(false);

            sourceRoot = Path.Combine(Path.GetTempPath(), $"SEE-{Guid.NewGuid()}");
        }

        /// <summary>
        /// Destroys all game objects created by <see cref="SetUp"/> and deletes <see cref="sourceRoot"/>.
        /// </summary>
        /// <returns>An enumerator that waits for the destruction.</returns>
        [UnityTearDown]
        public IEnumerator TearDown()
        {
            Destroyer.Destroy(sender);
            Destroyer.Destroy(receiver);
            Destroyer.Destroy(networkManagerObject);
            if (Directory.Exists(sourceRoot))
            {
                Directory.Delete(sourceRoot, recursive: true);
            }
            yield return null;
        }

        /// <summary>
        /// The values specific to a code window showing a file survive the network.
        /// </summary>
        [Test]
        public void TestRoundTripKeepsPath()
        {
            CodeWindow.CodeWindow codeWindow = AddCodeWindow();
            codeWindow.EnterFromText(new[] { "first", "second", "third" });
            codeWindow.ScrolledVisibleLine = 2;
            codeWindow.FilePath = "some/directory/Shared.cs";
            Assert.That(CodeValues(codeWindow).VisibleLine, Is.EqualTo(2));

            AssertRoundTripKeepsValues(codeWindow);
        }

        /// <summary>
        /// The values specific to a code window without a file survive the network.
        /// </summary>
        [Test]
        public void TestRoundTripKeepsText()
        {
            CodeWindow.CodeWindow codeWindow = AddCodeWindow();
            codeWindow.EnterFromText(new[] { "a = \"1;2\";", "", "äöüß" });

            AssertRoundTripKeepsValues(codeWindow);
        }

        /// <summary>
        /// The receiver creates a code window from the values of a code window, even if
        /// the game object the sender's window is attached to does not exist there.
        /// The text is shown exactly as it was shown to the sender.
        /// </summary>
        [Test]
        public void TestReceiverCreatesCodeWindow()
        {
            CodeWindow.CodeWindow codeWindow = AddCodeWindow();
            codeWindow.EnterFromText(new[] { "first", "second" });
            sentSpace.ActiveWindow = codeWindow;

            WindowSpace receivedSpace = Receive(Serialize());

            Assert.That(receivedSpace.Windows, Has.Count.EqualTo(1));
            Assert.That(receivedSpace.Windows[0], Is.TypeOf<CodeWindow.CodeWindow>());
            Assert.That(receivedSpace.Windows[0].Title, Is.EqualTo(codeWindowTitle));
            Assert.That(receivedSpace.Windows[0].gameObject, Is.SameAs(receiver));
            Assert.That(receivedSpace.ActiveWindow, Is.SameAs(receivedSpace.Windows[0]));
            Assert.That(CodeValues(receivedSpace.Windows[0]).Text, Is.EqualTo(CodeValues(codeWindow).Text));
        }

        /// <summary>
        /// The receiver shows its own copy of the file if its source code is in a different
        /// directory than that of the sender. This holds even if the sender's file exists, too,
        /// for instance, because both players use the same machine.
        /// </summary>
        /// <param name="senderFileExists">Whether the sender's file exists on the receiver's machine.</param>
        /// <returns>An enumerator that waits until the file was loaded.</returns>
        [UnityTest]
        public IEnumerator TestReceiverShowsItsOwnFile([Values(false, true)] bool senderFileExists)
        {
            AddCodeWindow().FilePath = senderFileExists ? CreateSourceFile("sender") : SourceFile("sender");
            string ownFile = CreateSourceFile("receiver");
            AttachReceiverToNode();

            yield return ReceiveAndAssertFile(ownFile);
        }

        /// <summary>
        /// The receiver shows the file at the path that was sent if its own graph element
        /// refers to a file that does not exist.
        /// </summary>
        /// <returns>An enumerator that waits until the file was loaded.</returns>
        [UnityTest]
        public IEnumerator TestReceiverFallsBackToSentPath()
        {
            string sentFile = CreateSourceFile("sender");
            AddCodeWindow().FilePath = sentFile;
            AttachReceiverToNode();

            yield return ReceiveAndAssertFile(sentFile);
        }

        /// <summary>
        /// The receiver shows the file at the path that was sent if the window is not
        /// attached to a graph element, such as the windows opened by the debugger.
        /// </summary>
        /// <returns>An enumerator that waits until the file was loaded.</returns>
        [UnityTest]
        public IEnumerator TestReceiverWithoutNodeUsesSentPath()
        {
            string sentFile = CreateSourceFile("sender");
            AddCodeWindow().FilePath = sentFile;

            yield return ReceiveAndAssertFile(sentFile);
        }

        /// <summary>
        /// A window that cannot be shared is skipped. It does not prevent other windows from
        /// being shared, not even if it is the active one.
        /// </summary>
        [Test]
        public void TestUnshareableWindowIsSkipped()
        {
            WindowSpaceTestWindow unshareable = sender.AddComponent<WindowSpaceTestWindow>();
            unshareable.Title = "Not shareable";
            sentSpace.AddWindow(unshareable);
            sentSpace.ActiveWindow = unshareable;
            AddCodeWindow().EnterFromText(new[] { "first" });

            WindowSpace receivedSpace = Receive(Serialize());

            Assert.That(receivedSpace.Windows.Select(window => window.Title), Is.EqualTo(new[] { codeWindowTitle }));
            Assert.That(receivedSpace.ActiveWindow == null, Is.True);
        }

        /// <summary>
        /// The receiver does not create anything for a kind of window it does not know,
        /// even if the sender gives the name of an existing type.
        /// </summary>
        /// <param name="kind">The kind of window claimed by the sender.</param>
        [TestCase("UnityEngine.Camera")]
        [TestCase("SEE.UI.Window.CodeWindow.CodeWindow")]
        [TestCase("")]
        public void TestUnknownKindIsSkipped(string kind)
        {
            CodeWindow.CodeWindow codeWindow = AddCodeWindow();
            codeWindow.EnterFromText(new[] { "first" });
            sentSpace.ActiveWindow = codeWindow;

            string original = Serialize();
            string manipulated = original.Replace("\"kind\":\"CodeWindow\"", $"\"kind\":\"{kind}\"");
            Assert.That(manipulated, Is.Not.EqualTo(original));
            LogAssert.Expect(LogType.Warning, new Regex("unknown kind"));

            WindowSpace receivedSpace = Receive(manipulated);

            Assert.That(receivedSpace.Windows, Is.Empty);
            Assert.That(receivedSpace.ActiveWindow == null, Is.True);
            // There is only the transform and the window space.
            Assert.That(receiver.GetComponents<Component>(), Has.Length.EqualTo(2));
        }

        /// <summary>
        /// Adds a new code window titled <see cref="codeWindowTitle"/> to the sender's window space.
        /// </summary>
        /// <returns>The new code window; it has no content yet.</returns>
        private CodeWindow.CodeWindow AddCodeWindow()
        {
            CodeWindow.CodeWindow codeWindow = sender.AddComponent<CodeWindow.CodeWindow>();
            codeWindow.Title = codeWindowTitle;
            sentSpace.AddWindow(codeWindow);
            return codeWindow;
        }

        /// <summary>
        /// Returns the path of the shared source file for the given <paramref name="player"/>.
        /// </summary>
        /// <param name="player">Name of the directory with the player's source code.</param>
        /// <returns>The absolute path; the file does not necessarily exist.</returns>
        private string SourceFile(string player)
        {
            return Path.Combine(sourceRoot, player, "src", codeWindowTitle);
        }

        /// <summary>
        /// Creates the shared source file for the given <paramref name="player"/>.
        /// </summary>
        /// <param name="player">Name of the directory with the player's source code.</param>
        /// <returns>The absolute path of the new file.</returns>
        private string CreateSourceFile(string player)
        {
            string path = SourceFile(player);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "class C\n{\n}\n");
            return path;
        }

        /// <summary>
        /// Lets the receiver's game object represent the node declared in the receiver's copy of
        /// the shared source file.
        /// </summary>
        private void AttachReceiverToNode()
        {
            Graph graph = new(Path.Combine(sourceRoot, "receiver"));
            Node node = new()
            {
                ID = "C",
                Type = "Class",
                Directory = "src",
                Filename = codeWindowTitle
            };
            graph.AddNode(node);
            receiver.AddComponent<NodeRef>().Value = node;
        }

        /// <summary>
        /// Sends the sender's window space to the receiver and asserts that the receiver's code
        /// window loads the file at <paramref name="expectedPath"/>.
        /// </summary>
        /// <param name="expectedPath">The path of the file expected to be shown.</param>
        /// <returns>An enumerator that waits until the file was loaded.</returns>
        private IEnumerator ReceiveAndAssertFile(string expectedPath)
        {
            CodeWindow.CodeWindow codeWindow = (CodeWindow.CodeWindow)Receive(Serialize()).Windows.Single();

            Assert.That(codeWindow.FilePath, Is.EqualTo(expectedPath));
            for (int frame = 0; frame < maximumLoadingFrames && codeWindow.IsLoading; frame++)
            {
                yield return null;
            }
            Assert.That(codeWindow.IsLoading, Is.False, "The file was not loaded.");
        }

        /// <summary>
        /// Serializes the sender's window space the way it is sent over the network.
        /// </summary>
        /// <returns>The serialized <see cref="SyncWindowSpaceAction"/>.</returns>
        private string Serialize()
        {
            SyncWindowSpaceAction action = new();
            action.UpdateSpace(sentSpace, execute: false);
            return ActionSerializer.Serialize(action);
        }

        /// <summary>
        /// Returns the window space values contained in <paramref name="serialized"/>.
        /// </summary>
        /// <param name="serialized">A serialized <see cref="SyncWindowSpaceAction"/>.</param>
        /// <returns>The deserialized values.</returns>
        private static WindowSpace.WindowSpaceValues Deserialize(string serialized)
        {
            return ((SyncWindowSpaceAction)ActionSerializer.Deserialize(serialized)).Space;
        }

        /// <summary>
        /// Re-creates the window space contained in <paramref name="serialized"/> for the receiver.
        /// </summary>
        /// <param name="serialized">A serialized <see cref="SyncWindowSpaceAction"/>.</param>
        /// <returns>The receiver's window space.</returns>
        private WindowSpace Receive(string serialized)
        {
            return WindowSpace.FromValueObject(Deserialize(serialized), receiver);
        }

        /// <summary>
        /// Returns the value object of the given <paramref name="window"/>.
        /// </summary>
        /// <param name="window">The window, which must be a code window.</param>
        /// <returns>The value object of <paramref name="window"/>.</returns>
        private static CodeWindow.CodeWindow.CodeWindowValues CodeValues(BaseWindow window)
        {
            return (CodeWindow.CodeWindow.CodeWindowValues)window.ToValueObject();
        }

        /// <summary>
        /// Asserts that the sender's window space consists of <paramref name="codeWindow"/> only and that
        /// all values of this window are the same after they were serialized and deserialized.
        /// </summary>
        /// <param name="codeWindow">The code window whose values are to be checked.</param>
        private void AssertRoundTripKeepsValues(CodeWindow.CodeWindow codeWindow)
        {
            CodeWindow.CodeWindow.CodeWindowValues expected = CodeValues(codeWindow);

            WindowSpace.WindowSpaceValues received = Deserialize(Serialize());

            Assert.That(received.Windows, Has.Count.EqualTo(1));
            Assert.That(received.Windows[0], Is.TypeOf<CodeWindow.CodeWindow.CodeWindowValues>());
            CodeWindow.CodeWindow.CodeWindowValues actual = (CodeWindow.CodeWindow.CodeWindowValues)received.Windows[0];
            Assert.That(actual.Title, Is.EqualTo(expected.Title));
            Assert.That(actual.AttachedTo, Is.EqualTo(expected.AttachedTo));
            Assert.That(actual.VisibleLine, Is.EqualTo(expected.VisibleLine));
            /// <see cref="JsonUtility"/> turns null into the empty string.
            Assert.That(actual.Path, Is.EqualTo(expected.Path ?? string.Empty));
            Assert.That(actual.Text, Is.EqualTo(expected.Text ?? string.Empty));
        }
    }
}
