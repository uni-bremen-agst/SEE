#if UNITY_EDITOR || DEVELOPMENT_BUILD
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SEE.Tools.AI
{
    /// <summary>
    /// Unit tests for the text of the dialog of <see cref="RunConfirmation"/>, in particular
    /// which parts of a command are shown in red, and for reading the code to show from a
    /// request (<see cref="AgentCommandServer.TryReadInsertedCode"/>).
    /// </summary>
    internal class TestRunConfirmation
    {
        /// <summary>The working directory of the commands (a disposable copy).</summary>
        private const string copy = @"C:\Temp\see-probe-1\worktree\App";

        /// <summary>The parts of <paramref name="command"/> shown in red.</summary>
        /// <param name="command">The command.</param>
        /// <param name="windows">Whether the command runs on Windows.</param>
        /// <param name="trusted">Further trusted files and folders, or null.</param>
        /// <returns>The red parts in their order.</returns>
        private static string[] RedParts(string command, bool windows = true, string[] trusted = null)
        {
            string text = RunConfirmation.Highlight(command, copy, windows, out _, trusted);
            return Regex.Matches(text, "<color=[^>]+><noparse>(.*?)</noparse></color>")
                        .Cast<Match>().Select(match => match.Groups[1].Value).ToArray();
        }

        /// <summary>The dialog text for <paramref name="command"/> without inserted code.</summary>
        /// <param name="command">The command.</param>
        /// <returns>The rich text.</returns>
        private static string Describe(string command) =>
            RunConfirmation.Describe("probe_run", command, copy, @"C:\Users\me\App", null, 60, true);

        /// <summary>A plain build command has no red parts.</summary>
        [Test]
        public void PlainCommandIsNotRisky()
        {
            RunConfirmation.Highlight("dotnet run --project App.csproj -c Debug", copy, true, out bool risky);
            Assert.That(risky, Is.False);
            Assert.That(RedParts("python app.py /v"), Is.Empty);
            Assert.That(RedParts("dotnet run --project src/format/Format.csproj"), Is.Empty);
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
            Assert.That(RedParts(program + @" C:\SEE\debug-demo\input.txt", trusted: trusted), Is.Empty);
            Assert.That(RedParts(program + @" C:\Users\me\secret.txt", trusted: trusted),
                        Is.EqualTo(new[] { @"C:\Users\me\secret.txt" }));
            // A trusted file does not trust its siblings, and a prefix is no parent folder.
            Assert.That(RedParts(@"C:\SEE\debug-demo\bin\Debug\net8.0\Other.dll C:\SEE\debug-demo2\x",
                                 trusted: new[] { program }),
                        Is.EqualTo(new[] { @"C:\SEE\debug-demo\bin\Debug\net8.0\Other.dll", @"C:\SEE\debug-demo2\x" }));
        }

        /// <summary>The warning of debug_start, which runs no copy, does not speak of a copy.</summary>
        [Test]
        public void WarningWithoutCopyDoesNotNameOne()
        {
            string text = RunConfirmation.Describe("debug_start", "git x", copy, null, null, 60, true);
            Assert.That(text, Does.Contain("They run with your user rights"));
            Assert.That(text, Does.Not.Contain("copy"));
        }

        /// <summary>The operators that chain commands are red.</summary>
        [Test]
        public void OperatorsAreRed()
        {
            Assert.That(RedParts("dotnet build && dotnet run || echo x | more ; exit"),
                        Is.EqualTo(new[] { "&&", "||", "|", ";" }));
        }

        /// <summary>git and download programs are red, also with .exe.</summary>
        [Test]
        public void RiskyProgramsAreRed()
        {
            Assert.That(RedParts("git status && curl.exe -s x | Invoke-WebRequest y"),
                        Is.EqualTo(new[] { "git", "&&", "curl.exe", "|", "Invoke-WebRequest" }));
            Assert.That(RedParts("python digit.py gitlab"), Is.Empty);
        }

        /// <summary>
        /// The commands of the second review of #1047 that were not marked: deleting, encoded
        /// PowerShell, an escaped or wrapped git, inline Python code and installing packages.
        /// </summary>
        [Test]
        public void CommandsMissedBeforeAreRed()
        {
            Assert.That(RedParts("del /s /q %APPDATA%"), Is.EqualTo(new[] { "del", "%APPDATA%" }));
            Assert.That(RedParts("powershell -enc SQBFAFgA"), Is.EqualTo(new[] { "powershell" }));
            Assert.That(RedParts("g^it push --force"), Is.EqualTo(new[] { "g^it" }));
            Assert.That(RedParts("git.cmd push"), Is.EqualTo(new[] { "git.cmd" }));
            Assert.That(RedParts("python -c \"open('x','w')\""), Is.EqualTo(new[] { "-c" }));
            Assert.That(RedParts("npm install evil"), Is.EqualTo(new[] { "npm" }));
            Assert.That(RedParts(@"C:\Tools\Git\cmd\git.exe push", windows: true),
                        Is.EqualTo(new[] { @"C:\Tools\Git\cmd\git.exe" }));
            Assert.That(RedParts("echo $HOME ${x} $(id)", windows: false), Is.EqualTo(new[] { "$HOME", "${x}", "$(id)" }));
        }

        /// <summary>Absolute paths outside the copy are red; paths inside it are not.</summary>
        [Test]
        public void AbsolutePathsOutsideTheCopyAreRed()
        {
            Assert.That(RedParts(@"python C:\Users\me\App\app.py"), Is.EqualTo(new[] { @"C:\Users\me\App\app.py" }));
            Assert.That(RedParts(@"python C:\Temp\see-probe-1\worktree\App\app.py"), Is.Empty);
            Assert.That(RedParts(@"dotnet build --out=D:\x"), Is.EqualTo(new[] { @"--out=D:\x" }));
            Assert.That(RedParts(@"dir \\server\share"), Is.EqualTo(new[] { @"\\server\share" }));
        }

        /// <summary>On Windows, "/s" is an option; "/home/x" is a path everywhere.</summary>
        [Test]
        public void SlashOptionsAreNotPathsOnWindows()
        {
            Assert.That(RedParts("dir /s"), Is.Empty);
            Assert.That(RedParts("cat /home/x"), Is.EqualTo(new[] { "/home/x" }));
            Assert.That(RedParts("ls /s", windows: false), Is.EqualTo(new[] { "/s" }));
        }

        /// <summary>Paths into parent folders and the home folder are red.</summary>
        [Test]
        public void ParentAndHomeFoldersAreRed()
        {
            Assert.That(RedParts(@"type ..\..\x"), Is.EqualTo(new[] { @"..\..\x" }));
            Assert.That(RedParts("cat ~/.ssh/id_rsa"), Is.EqualTo(new[] { "~/.ssh/id_rsa" }));
        }

        /// <summary>A line break separates commands in sh, so it is red and visible.</summary>
        [Test]
        public void LineBreaksAreRedAndVisible()
        {
            Assert.That(RedParts("echo a\nrm x"), Is.EqualTo(new[] { " [line break] ", "rm" }));
        }

        /// <summary>
        /// TextMeshPro breaks lines at tabs, so a run of tabs is shown as one mark in all text
        /// from the agent, also in the working directory.
        /// </summary>
        [Test]
        public void TabsAreShownAsMarks()
        {
            Assert.That(RunConfirmation.Plain("a\tb"), Is.EqualTo("<noparse>a [tab] b</noparse>"));
            Assert.That(RunConfirmation.Plain("a" + new string('\t', 500) + "b"),
                        Is.EqualTo("<noparse>a [500 tabs] b</noparse>"));
            string text = Describe("dotnet run\t\t\tdel x");
            Assert.That(text, Does.Not.Contain("\t"));
            Assert.That(text, Does.Contain("[3 tabs]"));
            Assert.That(RunConfirmation.Describe("t", "app", "C:\\A\tB", null, null, 60, true), Does.Contain("A [tab] B"));
        }

        /// <summary>
        /// A run of spaces is shown as a mark: thousands of spaces wrapped to many empty lines and
        /// pushed the rest of the command (e.g. "&amp; del x") far below what the user reads.
        /// </summary>
        [Test]
        public void RunsOfSpacesAreShownAsMarks()
        {
            Assert.That(RunConfirmation.Plain("a  b"), Is.EqualTo("<noparse>a  b</noparse>"));
            Assert.That(RunConfirmation.Plain("a" + new string(' ', 3000) + "b"),
                        Is.EqualTo("<noparse>a [3000 spaces] b</noparse>"));
            string text = Describe("dotnet run" + new string(' ', 3000) + "& del x");
            Assert.That(text, Does.Contain("[3000 spaces]"));
            Assert.That(text, Does.Not.Contain("   "));
        }

        /// <summary>
        /// Characters that show nothing (or look like a space) are written as their code in all
        /// text from the agent; a run of the same one as one mark.
        /// </summary>
        [Test]
        public void InvisibleCharactersAreShownAsCodes()
        {
            // Zero-width space, non-joiner and joiner, word joiner, byte order mark, right-to-left
            // override and isolate, soft hyphen, no-break space, em space, ideographic space,
            // backspace, escape, private use, line separator without Visible, unassigned.
            foreach (string invisible in new[] { "\u200B", "\u200C", "\u200D", "\u2060", "\uFEFF", "\u202E", "\u2067",
                                                 "\u00AD", "\u00A0", "\u2003", "\u3000", "\u0008", "\u001B", "\uE000",
                                                 "\u2028", "\u0378" })
            {
                string code = $"[U+{(int)invisible[0]:X4}]";
                Assert.That(RunConfirmation.Plain("rm" + invisible + "x"), Is.EqualTo($"<noparse>rm{code}x</noparse>"), code);
                string text = RunConfirmation.Describe("probe_run", "dotnet" + invisible + "run", copy, null,
                    new List<RunConfirmation.InsertedCode> { new("a" + invisible + ".cs", 1, new[] { "x" + invisible }) },
                    60, true);
                // Ordinal: Unity's NUnit compares culture-sensitively, where an ignorable character
                // such as U+200C is found in every string.
                Assert.That(text.Replace("<\u200B/", "").IndexOf(invisible, System.StringComparison.Ordinal),
                            Is.EqualTo(-1), code);
            }
            Assert.That(RunConfirmation.ShowInvisible("a" + new string('\u00A0', 40) + "b"), Is.EqualTo("a[40 x U+00A0]b"));
            Assert.That(RunConfirmation.ShowInvisible("\uD800x"), Is.EqualTo("[U+D800]x"));  // a lone surrogate
            Assert.That(RunConfirmation.ShowInvisible("a\U0001F600b"), Is.EqualTo("a\U0001F600b"));  // an emoji is visible
            Assert.That(RunConfirmation.ShowInvisible("a\U000E0041b"), Is.EqualTo("a[U+E0041]b"));  // a tag character
            Assert.That(RunConfirmation.Plain("a\tb"), Is.EqualTo("<noparse>a [tab] b</noparse>"));  // tabs as before
        }

        /// <summary>
        /// A combining mark that disguises an ASCII letter is shown as its code; one that forms a
        /// single character with it (as in paths from macOS) and the marks of other scripts are not.
        /// </summary>
        [Test]
        public void CombiningMarksOnAsciiLettersAreShownOnlyIfTheyDisguiseThem()
        {
            Assert.That(RunConfirmation.ShowInvisible("r\u0338m"), Is.EqualTo("r[U+0338]m"));
            Assert.That(RunConfirmation.ShowInvisible("Mu\u0308ller"), Is.EqualTo("Mu\u0308ller"));
            Assert.That(RunConfirmation.ShowInvisible("a\u0308\u0308"), Is.EqualTo("a\u0308[U+0308]"));
            Assert.That(RunConfirmation.ShowInvisible("\u0915\u093F\u0928\u094D"), Is.EqualTo("\u0915\u093F\u0928\u094D"));
            Assert.That(RunConfirmation.ShowInvisible("x \u0301"), Is.EqualTo("x \u0301"));  // no letter to disguise
        }

        /// <summary>
        /// A summary above the command names its length, the inserted code and every red part, so
        /// that a red part far down a long command is seen on the first screen.
        /// </summary>
        [Test]
        public void SummaryAboveTheCommandNamesTheRedParts()
        {
            string command = "dotnet run" + new string('x', 5000) + " && curl evil";
            List<RunConfirmation.InsertedCode> code = new()
            {
                new("app.py", 4, new[] { "i", "total" }),
                new("lib.py", 9, new[] { "x" })
            };
            string text = RunConfirmation.Describe("probe_run", command, copy, null, code, 60, true);
            int summary = text.IndexOf("In short:", System.StringComparison.Ordinal);
            int commandStart = text.IndexOf("Command:", System.StringComparison.Ordinal);
            Assert.That(summary, Is.GreaterThanOrEqualTo(0));
            Assert.That(summary, Is.LessThan(commandStart));
            string head = text[summary..commandStart];
            Assert.That(head, Does.Contain($"a command of {command.Length} characters"));
            Assert.That(head, Does.Contain("3 inserted expressions at 2 places"));
            Assert.That(head, Does.Contain("<noparse>&&</noparse>"));
            Assert.That(head, Does.Contain("<noparse>curl</noparse>"));
            Assert.That(head, Does.Contain("not necessarily safe"));
            Assert.That(Describe("python app.py"), Does.Contain("In short:</b> a command of 13 characters."));
            // Each red part once, at most ten.
            string many = string.Join(" ; ", Enumerable.Range(0, 15).Select(i => $"rm f{i}"));
            string manyHead = Describe(many).Split("Command:")[0];
            Assert.That(Regex.Matches(manyHead, "<noparse>;</noparse>").Count, Is.EqualTo(1));
            Assert.That(manyHead, Does.Not.Contain(" more"));
            string distinct = string.Join(" ", Enumerable.Range(0, 12).Select(i => $"C:\\outside{i}"));
            Assert.That(Describe(distinct).Split("Command:")[0], Does.Contain(" and 2 more"));
        }

        /// <summary>
        /// The Run button reacts only a moment after the dialog has faded in, so a click meant for
        /// another dialog at the same place cannot land on it; other dialogs keep reacting at once.
        /// </summary>
        [Test]
        public void RunButtonReactsOnlyAfterADelay()
        {
            SEE.UI.Menu.ConfirmConfiguration configuration = RunConfirmation.Configuration("text");
            Assert.That(configuration.YesDelaySeconds, Is.GreaterThanOrEqualTo(1));
            Assert.That(configuration.YesText, Is.EqualTo("Run"));
            float usable = SEE.UI.Menu.ConfirmDialog.YesUsableFrom(100, configuration.YesDelaySeconds);
            Assert.That(usable, Is.GreaterThanOrEqualTo(100 + 1 + configuration.YesDelaySeconds));  // after fading in
            Assert.That(SEE.UI.Menu.ConfirmDialog.YesUsableFrom(100, 0), Is.LessThanOrEqualTo(100));
            Assert.That(new SEE.UI.Menu.ConfirmConfiguration("x").YesDelaySeconds, Is.EqualTo(0));
        }

        /// <summary>
        /// Stopping the agent in Ask SEE also closes another consent dialog it asked for (the
        /// installation of the debug adapter), which before waited for an answer for good.
        /// </summary>
        [Test]
        public void StopAllAlsoCancelsOtherConsentDialogsOfTheAgent()
        {
            using System.Threading.CancellationTokenSource source = new();
            System.IDisposable registration = RunConfirmation.StopWith(source);
            Assert.That(RunConfirmation.IsAsking, Is.True);
            RunConfirmation.StopAll();
            Assert.That(source.IsCancellationRequested, Is.True);
            registration.Dispose();
            registration.Dispose();  // a second time does nothing
            Assert.That(RunConfirmation.IsAsking, Is.False);
        }

        /// <summary>
        /// The characters that TextMeshPro also starts a new line at (vertical tab, form feed, ETX,
        /// NEL, line and paragraph separator) are shown as a visible mark in the command, the
        /// inserted code and its file name, so that nothing can be pushed out of sight.
        /// </summary>
        [Test]
        public void AllLineBreaksOfTextMeshProAreVisible()
        {
            foreach (string separator in new[] { "\v", "\f", "\u0003", "\u0085", "\u2028", "\u2029", "\r", "\r\n" })
            {
                string shown = string.Concat(System.Linq.Enumerable.Repeat(separator, 3));
                Assert.That(RunConfirmation.Visible("sum" + shown + "Hidden()"),
                            Is.EqualTo("sum [line break]  [line break]  [line break] Hidden()"), $"U+{(int)separator[0]:X4}");
                Assert.That(RedParts("dotnet run" + separator + "del x"), Is.EqualTo(new[] { " [line break] ", "del" }),
                            $"U+{(int)separator[0]:X4}");
                List<RunConfirmation.InsertedCode> code = new() { new("a" + separator + "b.cs", 1, new[] { "x" + separator + "y" }) };
                string text = RunConfirmation.Describe("probe_run", "dotnet run", copy, null, code, 60, true);
                Assert.That(text, Does.Not.Contain(separator), $"U+{(int)separator[0]:X4}");
            }
        }

        /// <summary>The command cannot end the noparse tag and hide parts of itself.</summary>
        [Test]
        public void CommandCannotInjectRichText()
        {
            string text = RunConfirmation.Highlight("echo </noparse><color=#00000000>hidden", copy, true, out _);
            Assert.That(text, Does.Not.Contain("</noparse><color=#00000000>"));
            Assert.That(text, Does.Contain("<\u200B/noparse>"));
        }

        /// <summary>The description names the command, the folder, the copied project and the time limit.</summary>
        [Test]
        public void DescriptionNamesEverything()
        {
            string text = Describe("dotnet run");
            Assert.That(text, Does.Contain("probe_run"));
            Assert.That(text, Does.Contain("dotnet run"));
            Assert.That(text, Does.Contain(copy));
            Assert.That(text, Does.Contain(@"C:\Users\me\App"));
            Assert.That(text, Does.Contain("60 s"));
        }

        /// <summary>
        /// The warning is shown for every command, also one without red parts; the note on red
        /// parts says that unmarked parts are not necessarily safe.
        /// </summary>
        [Test]
        public void WarningIsAlwaysShown()
        {
            foreach (string command in new[] { "python app.py", "git pull" })
            {
                Assert.That(Describe(command), Does.Contain("They run with your user rights"));
                Assert.That(Describe(command), Does.Contain("change or delete any of your files"));
            }
            Assert.That(Describe("python app.py"), Does.Not.Contain("not necessarily safe"));
            Assert.That(Describe("git pull"), Does.Contain("not necessarily safe"));
        }

        /// <summary>A long command is shown completely; the dialog scrolls instead of cutting it.</summary>
        [Test]
        public void LongCommandIsShownCompletely()
        {
            string command = "python app.py " + string.Join(" ", Enumerable.Range(0, 500).Select(i => $"arg{i}"))
                             + " && rm -rf end";
            string text = Describe(command);
            Assert.That(text, Does.Contain("arg499"));
            Assert.That(text, Does.Contain("end"));
        }

        /// <summary>
        /// Every inserted expression is shown with its file and line, literally and on one line.
        /// probe_run rejects an expression like the one writing a file before it asks (probe_check.py);
        /// the dialog shows whatever it gets all the same.
        /// </summary>
        [Test]
        public void InsertedProbesAreShownWithFileAndLine()
        {
            List<RunConfirmation.InsertedCode> code = new()
            {
                new("app.py", 4, new[] { "i", "open('victim.txt', 'w').write('pwned')" }),
                new("lib/b.py", 9, new[] { "x</noparse>\nimport os" })
            };
            string text = RunConfirmation.Describe("probe_run", "python app.py", copy, null, code, 60, true);
            Assert.That(text, Does.Contain("the probes it inserts"));
            Assert.That(text, Does.Contain("They may only read values"));
            Assert.That(text, Does.Contain("app.py</noparse>, before line 4:"));
            Assert.That(text, Does.Contain("open('victim.txt', 'w').write('pwned')"));
            Assert.That(text, Does.Contain("lib/b.py</noparse>, before line 9:"));
            Assert.That(text, Does.Contain("x<\u200B/noparse> [line break] import os"));
            Assert.That(Describe("python app.py"), Does.Not.Contain("the probes it inserts"));
        }

        /// <summary>
        /// Further settings the program is started with (for debug_start: the preLaunchTask and the
        /// environment variables of the launch configuration) are shown literally and on one line.
        /// </summary>
        [Test]
        public void LaunchSettingsAreShown()
        {
            List<(string name, string value)> settings = new()
            {
                ("preLaunchTask", "build"),
                ("environment variable DOTNET_STARTUP_HOOKS", @"C:\x\hook.dll"),
                ("environment variable A", "1\u2028</noparse>hidden")
            };
            string text = RunConfirmation.Describe("debug_start", "app.dll", @"C:\App", null, null, 60, true, null, settings);
            Assert.That(text, Does.Contain("with these settings:"));
            Assert.That(text, Does.Contain("preLaunchTask</noparse>: <b><noparse>build"));
            Assert.That(text, Does.Contain(@"DOTNET_STARTUP_HOOKS</noparse>: <b><noparse>C:\x\hook.dll"));
            Assert.That(text, Does.Contain("1 [line break] <\u200B/noparse>hidden"));
            Assert.That(Describe("dotnet run"), Does.Not.Contain("with these settings"));
        }

        /// <summary>The probes of a confirm_run request are read; malformed ones are rejected.</summary>
        [Test]
        public void ProbesOfTheRequestAreRead()
        {
            JToken probes = JToken.Parse("[{\"file\": \"app.py\", \"line\": 4, \"expressions\": [\"i\", \"total\"]}]");
            Assert.That(AgentCommandServer.TryReadInsertedCode(probes, out List<RunConfirmation.InsertedCode> code), Is.True);
            Assert.That(code, Has.Count.EqualTo(1));
            Assert.That(code[0].File, Is.EqualTo("app.py"));
            Assert.That(code[0].Line, Is.EqualTo(4));
            Assert.That(code[0].Expressions, Is.EqualTo(new[] { "i", "total" }));

            Assert.That(AgentCommandServer.TryReadInsertedCode(null, out code), Is.True);
            Assert.That(code, Is.Empty);
            foreach (string bad in new[] { "{}", "[{\"file\": \"a.py\", \"line\": \"4\", \"expressions\": []}]",
                                           "[{\"file\": \"a.py\", \"line\": 4, \"expressions\": [1]}]", "[3]" })
            {
                Assert.That(AgentCommandServer.TryReadInsertedCode(JToken.Parse(bad), out _), Is.False, bad);
            }
        }
    }
}
#endif
