#if UNITY_EDITOR || DEVELOPMENT_BUILD
using NUnit.Framework;

namespace SEE.Tools.AI
{
    /// <summary>
    /// Unit tests for the text of the dialog of <see cref="RunConfirmation"/>, in particular
    /// which parts of a command are shown in red.
    /// </summary>
    internal class TestRunConfirmation
    {
        /// <summary>The working directory of the commands (a disposable copy).</summary>
        private const string copy = @"C:\Temp\see-probe-1\worktree\App";

        /// <summary>The parts of <paramref name="command"/> shown in red.</summary>
        private static string[] RedParts(string command, bool windows = true, string[] trusted = null)
        {
            string text = RunConfirmation.Highlight(command, copy, windows, out _, trusted);
            System.Collections.Generic.List<string> red = new();
            foreach (System.Text.RegularExpressions.Match match in
                     System.Text.RegularExpressions.Regex.Matches(text, "<color=[^>]+><noparse>(.*?)</noparse></color>"))
            {
                red.Add(match.Groups[1].Value);
            }
            return red.ToArray();
        }

        /// <summary>A plain build command has no red parts.</summary>
        [Test]
        public void PlainCommandIsNotRisky()
        {
            RunConfirmation.Highlight("dotnet run --project App.csproj", copy, true, out bool risky);
            Assert.IsFalse(risky);
            CollectionAssert.IsEmpty(RedParts("python app.py /v"));
        }

        /// <summary>
        /// For debug_start, the debugged program and its project are trusted and not red;
        /// other absolute paths still are.
        /// </summary>
        [Test]
        public void TrustedProgramAndProjectAreNotRed()
        {
            const string program = @"C:\SEE\debug-demo\bin\Debug\net8.0\DebugDemo.dll";
            string[] trusted = { program, @"C:\SEE\debug-demo" };
            CollectionAssert.IsEmpty(RedParts(program + @" C:\SEE\debug-demo\input.txt", trusted: trusted));
            CollectionAssert.AreEqual(new[] { @"C:\Users\me\secret.txt" },
                                      RedParts(program + @" C:\Users\me\secret.txt", trusted: trusted));
            // A trusted file does not trust its siblings, and a prefix is no parent folder.
            CollectionAssert.AreEqual(new[] { @"C:\SEE\debug-demo\bin\Debug\net8.0\Other.dll", @"C:\SEE\debug-demo2\x" },
                                      RedParts(@"C:\SEE\debug-demo\bin\Debug\net8.0\Other.dll C:\SEE\debug-demo2\x",
                                               trusted: new[] { program }));
        }

        /// <summary>The operators that chain commands are red.</summary>
        [Test]
        public void OperatorsAreRed()
        {
            CollectionAssert.AreEqual(new[] { "&&", "||", "|", ";" },
                                      RedParts("dotnet build && dotnet run || echo x | more ; exit"));
        }

        /// <summary>git and download programs are red, also with .exe.</summary>
        [Test]
        public void RiskyProgramsAreRed()
        {
            CollectionAssert.AreEqual(new[] { "git", "&&", "curl.exe", "|", "Invoke-WebRequest" },
                                      RedParts("git status && curl.exe -s x | Invoke-WebRequest y"));
            CollectionAssert.IsEmpty(RedParts("python digit.py gitlab"));
        }

        /// <summary>Absolute paths outside the copy are red; paths inside it are not.</summary>
        [Test]
        public void AbsolutePathsOutsideTheCopyAreRed()
        {
            CollectionAssert.AreEqual(new[] { @"C:\Users\me\App\app.py" },
                                      RedParts(@"python C:\Users\me\App\app.py"));
            CollectionAssert.IsEmpty(RedParts(@"python C:\Temp\see-probe-1\worktree\App\app.py"));
            CollectionAssert.AreEqual(new[] { @"--out=D:\x" }, RedParts(@"dotnet build --out=D:\x"));
            CollectionAssert.AreEqual(new[] { @"\\server\share" }, RedParts(@"dir \\server\share"));
        }

        /// <summary>On Windows, "/s" is an option; "/home/x" is a path everywhere.</summary>
        [Test]
        public void SlashOptionsAreNotPathsOnWindows()
        {
            CollectionAssert.IsEmpty(RedParts("dir /s"));
            CollectionAssert.AreEqual(new[] { "/home/x" }, RedParts("cat /home/x"));
            CollectionAssert.AreEqual(new[] { "/s" }, RedParts("ls /s", windows: false));
        }

        /// <summary>Paths into parent folders and the home folder are red.</summary>
        [Test]
        public void ParentAndHomeFoldersAreRed()
        {
            CollectionAssert.AreEqual(new[] { @"..\..\x" }, RedParts(@"type ..\..\x"));
            CollectionAssert.AreEqual(new[] { "~/.ssh/id_rsa" }, RedParts("cat ~/.ssh/id_rsa"));
        }

        /// <summary>A line break separates commands in sh, so it is red and visible.</summary>
        [Test]
        public void LineBreaksAreRedAndVisible()
        {
            CollectionAssert.AreEqual(new[] { " [line break] " }, RedParts("echo a\nrm x"));
        }

        /// <summary>The command cannot end the noparse tag and hide parts of itself.</summary>
        [Test]
        public void CommandCannotInjectRichText()
        {
            string text = RunConfirmation.Highlight("echo </noparse><color=#00000000>hidden", copy, true, out _);
            StringAssert.DoesNotContain("</noparse><color=#00000000>", text);
            StringAssert.Contains("<\u200B/noparse>", text);
        }

        /// <summary>The description names the command, the folder, the copied project and the time limit.</summary>
        [Test]
        public void DescriptionNamesEverything()
        {
            string text = RunConfirmation.Describe("probe_run", "dotnet run", copy, @"C:\Users\me\App", 60, true);
            StringAssert.Contains("probe_run", text);
            StringAssert.Contains("dotnet run", text);
            StringAssert.Contains(copy, text);
            StringAssert.Contains(@"C:\Users\me\App", text);
            StringAssert.Contains("60 s", text);
            StringAssert.DoesNotContain("Red parts", text);
            StringAssert.Contains("Red parts", RunConfirmation.Describe("probe_run", "git pull", copy, null, 60, true));
        }
    }
}
#endif
