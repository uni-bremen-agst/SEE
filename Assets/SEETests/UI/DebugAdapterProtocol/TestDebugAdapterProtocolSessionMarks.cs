using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using SEE.UI.Window.CodeWindow;
using SEE.Utils;
using TMPro;
using UnityEngine;

namespace SEE.UI.DebugAdapterProtocol
{
    /// <summary>
    /// Tests that <see cref="DebugAdapterProtocolSession"/> clears the marks of the stop position
    /// and of the frame selected in the call stack window, also across different code windows.
    /// </summary>
    internal class TestDebugAdapterProtocolSessionMarks
    {
        /// <summary>
        /// The text of a code window in which no line is marked.
        /// </summary>
        private const string unmarkedText = "<color=#CCCCCC>1 first\n<color=#CCCCCC>2 second\n<color=#CCCCCC>3 third";

        /// <summary>
        /// The line of the stop position.
        /// </summary>
        private const int stopLine = 3;

        /// <summary>
        /// The game objects created by a test.
        /// </summary>
        private readonly List<GameObject> gameObjects = new();

        /// <summary>
        /// The debug session under test.
        /// </summary>
        private DebugAdapterProtocolSession session;

        /// <summary>
        /// The code window in which <see cref="stopLine"/> is marked as the stop position.
        /// </summary>
        private CodeWindow stopWindow;

        /// <summary>
        /// Creates a session stopped at <see cref="stopLine"/> of <see cref="stopWindow"/>.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            session = NewGameObject("Session").AddComponent<DebugAdapterProtocolSession>();
            stopWindow = NewCodeWindow("Stop");
            stopWindow.MarkLine(stopLine);
            SetField(session, "lastCodeWindow", stopWindow);
            SetField(session, "lastCodeLine", stopLine);
        }

        /// <summary>
        /// Destroys all game objects created by the test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            foreach (GameObject gameObject in gameObjects)
            {
                Destroyer.Destroy(gameObject);
            }
            gameObjects.Clear();
        }

        /// <summary>
        /// The mark of a selected frame in another file is removed; the stop position stays marked.
        /// </summary>
        [Test]
        public void SelectedFrameInOtherWindowIsCleared()
        {
            CodeWindow callerWindow = NewCodeWindow("Caller");
            Select(callerWindow, 1);

            Invoke("ClearSelectedFrameMark");

            Assert.AreEqual(unmarkedText, Text(callerWindow));
            AssertOnlyMarked(stopWindow, stopLine);
        }

        /// <summary>
        /// A selected frame in the file of the stop position replaces the mark of the stop position,
        /// which must be marked again once another frame is selected.
        /// </summary>
        [Test]
        public void StopPositionIsRestoredInSameWindow()
        {
            Select(stopWindow, 1);
            AssertOnlyMarked(stopWindow, 1);

            Invoke("ClearSelectedFrameMark");

            AssertOnlyMarked(stopWindow, stopLine);
        }

        /// <summary>
        /// When the debuggee continues or the session ends, both marks are removed.
        /// </summary>
        /// <param name="sameWindow">Whether the selected frame is in the file of the stop position.</param>
        [Test]
        public void AllMarksAreCleared([Values] bool sameWindow)
        {
            CodeWindow selectedWindow = sameWindow ? stopWindow : NewCodeWindow("Caller");
            Select(selectedWindow, 1);

            Invoke("ClearLastCodePosition");

            Assert.AreEqual(unmarkedText, Text(stopWindow));
            Assert.AreEqual(unmarkedText, Text(selectedWindow));
        }

        /// <summary>
        /// Clearing the marks does not fail if the user has closed the code windows.
        /// </summary>
        [Test]
        public void ClosedWindowsAreIgnored()
        {
            CodeWindow callerWindow = NewCodeWindow("Caller");
            Select(callerWindow, 1);
            Object.DestroyImmediate(callerWindow);
            Object.DestroyImmediate(stopWindow);

            Assert.DoesNotThrow(() => Invoke("ClearLastCodePosition"));
        }

        /// <summary>
        /// Marks <paramref name="line"/> in <paramref name="window"/> as the selected frame.
        /// </summary>
        /// <param name="window">The code window showing the frame.</param>
        /// <param name="line">The line of the frame.</param>
        private void Select(CodeWindow window, int line)
        {
            window.MarkLine(line);
            SetField(session, "selectedFrameCodeWindow", window);
        }

        /// <summary>
        /// Asserts that <paramref name="line"/> is the only marked line of <paramref name="window"/>.
        /// </summary>
        /// <param name="window">The code window.</param>
        /// <param name="line">The line expected to be marked (1-based).</param>
        private static void AssertOnlyMarked(CodeWindow window, int line)
        {
            string[] lines = unmarkedText.Split('\n');
            lines[line - 1] = lines[line - 1].Replace("#CCCCCC", "#FF0000");
            Assert.AreEqual(string.Join("\n", lines), Text(window));
        }

        /// <summary>
        /// Creates a code window showing <see cref="unmarkedText"/>.
        /// </summary>
        /// <param name="name">The name of the game object.</param>
        /// <returns>The code window.</returns>
        private CodeWindow NewCodeWindow(string name)
        {
            GameObject gameObject = NewGameObject(name);
            TextMeshProUGUI textMesh = gameObject.AddComponent<TextMeshProUGUI>();
            textMesh.text = unmarkedText;
            CodeWindow window = gameObject.AddComponent<CodeWindow>();
            SetField(window, "textMesh", textMesh);
            return window;
        }

        /// <summary>
        /// Creates a game object that is destroyed after the test.
        /// </summary>
        /// <param name="name">The name of the game object.</param>
        /// <returns>The game object.</returns>
        private GameObject NewGameObject(string name)
        {
            GameObject gameObject = new(name);
            gameObjects.Add(gameObject);
            return gameObject;
        }

        /// <summary>
        /// Returns the text shown by <paramref name="window"/>.
        /// </summary>
        /// <param name="window">The code window.</param>
        /// <returns>The text including its color tags.</returns>
        private static string Text(CodeWindow window)
        {
            return window.GetComponent<TextMeshProUGUI>().text;
        }

        /// <summary>
        /// Sets the private field <paramref name="name"/> of <paramref name="target"/>.
        /// </summary>
        /// <param name="target">The object whose field is set.</param>
        /// <param name="name">The name of the field.</param>
        /// <param name="value">The new value.</param>
        private static void SetField(object target, string name, object value)
        {
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"Field {name} not found.");
            field.SetValue(target, value);
        }

        /// <summary>
        /// Calls the private parameterless method <paramref name="name"/> of <see cref="session"/>.
        /// </summary>
        /// <param name="name">The name of the method.</param>
        private void Invoke(string name)
        {
            MethodInfo method = typeof(DebugAdapterProtocolSession).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(method, $"Method {name} not found.");
            method.Invoke(session, null);
        }
    }
}
