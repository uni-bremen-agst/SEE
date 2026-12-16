using NUnit.Framework;
using SEE.Scanner;
using SEE.Scanner.Antlr;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SEE.UI.Window.CodeWindow
{
    /// <summary>
    /// Tests how <see cref="CodeWindow"/> splits source code into numbered lines.
    /// </summary>
    [TestFixture]
    public class TestCodeWindow
    {
        /// <summary>
        /// The game object hosting the code window.
        /// </summary>
        private GameObject gameObject;

        /// <summary>
        /// The code window under test.
        /// </summary>
        private CodeWindow codeWindow;

        /// <summary>
        /// Creates a fresh code window for each test.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            gameObject = new GameObject("CodeWindowTest");
            codeWindow = gameObject.AddComponent<CodeWindow>();
            codeWindow.Title = "Test.cs";
        }

        /// <summary>
        /// Destroys the temporary game object after each test.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (gameObject != null)
            {
                Object.DestroyImmediate(gameObject);
            }
        }

        /// <summary>
        /// Verifies that a comment spanning multiple lines is shown with the same lines and line numbers as in
        /// the source code, no matter which line endings are used. The lexer yields such a comment as a single
        /// token containing the line endings. The comment contains an empty line, which must be preserved.
        /// </summary>
        /// <param name="newline">The line ending used in the source code.</param>
        [TestCase("\n", TestName = "TestMultiLineCommentLF")]
        [TestCase("\r", TestName = "TestMultiLineCommentCR")]
        [TestCase("\r\n", TestName = "TestMultiLineCommentCRLF")]
        public void TestMultiLineComment(string newline)
        {
            AssertShownAsIs(newline, "/* first line", "", "   third line */", "class C", "{", "}");
        }

        /// <summary>
        /// Verifies that a verbatim string spanning multiple lines is shown with the same lines and line numbers
        /// as in the source code, no matter which line endings are used. The lexer yields such a string as a
        /// single token containing the line endings.
        /// </summary>
        /// <param name="newline">The line ending used in the source code.</param>
        [TestCase("\n", TestName = "TestMultiLineStringLF")]
        [TestCase("\r", TestName = "TestMultiLineStringCR")]
        [TestCase("\r\n", TestName = "TestMultiLineStringCRLF")]
        public void TestMultiLineString(string newline)
        {
            AssertShownAsIs(newline, "string s = @\"first line", "", "third line\";", "int i = 0;");
        }

        /// <summary>
        /// Asserts that the code window shows exactly the given <paramref name="sourceLines"/>, each preceded
        /// by its line number, if they are joined by <paramref name="newline"/>.
        /// </summary>
        /// <param name="newline">The line ending used to join the <paramref name="sourceLines"/>.</param>
        /// <param name="sourceLines">The lines of the C# source code. There must be fewer than ten, so that
        /// the line numbers need no padding.</param>
        private void AssertShownAsIs(string newline, params string[] sourceLines)
        {
            EnterFromTokens(AntlrToken.FromString(string.Join(newline, sourceLines), AntlrLanguage.CSharp));

            string[] expected = sourceLines.Select((line, index) => $"{index + 1} {line}").ToArray();
            Assert.That(ShownLines(), Is.EqualTo(expected));
        }

        /// <summary>
        /// Returns the lines shown in the code window, including line numbers, but without rich-text tags.
        /// </summary>
        /// <returns>The lines shown in the code window.</returns>
        private string[] ShownLines()
        {
            // The value object contains the text because the code window has no file path.
            string text = ((CodeWindow.CodeWindowValues)codeWindow.ToValueObject()).Text;
            return Regex.Replace(text, "</?noparse>|</?color[^>]*>", string.Empty).Split('\n');
        }

        /// <summary>
        /// Calls the private method <c>EnterFromTokens</c> of the code window.
        /// </summary>
        /// <param name="tokens">The tokens to be shown in the code window.</param>
        private void EnterFromTokens(IEnumerable<SEEToken> tokens)
        {
            MethodInfo method = typeof(CodeWindow).GetMethod("EnterFromTokens",
                                                             BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(method, Is.Not.Null, "Could not find method 'EnterFromTokens'.");

            method.Invoke(codeWindow, new object[] { tokens, null });
        }
    }
}
