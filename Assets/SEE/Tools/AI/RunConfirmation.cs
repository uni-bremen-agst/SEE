#if UNITY_EDITOR || DEVELOPMENT_BUILD
using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEngine;
using SEE.UI.Menu;

namespace SEE.Tools.AI
{
    /// <summary>
    /// Asks the user in SEE whether a program that an AI agent wants to start may run, for the
    /// <c>confirm_run</c> command of <see cref="AgentCommandServer"/> (used by <c>probe_run</c>)
    /// and for <c>debug_start</c>.
    ///
    /// The dialog shows the exact command, its working directory and all code the agent inserts
    /// into the program (the expressions of <c>probe_run</c>, with file and line), completely and,
    /// if needed, in a scroll view. It always warns that the program runs with the user's rights
    /// and can change any of the user's files. Parts of the command that often reach outside the
    /// working directory are also shown in red (e.g. paths outside the working directory and the
    /// trusted paths, which for <c>debug_start</c> are the debugged program and its project, "..",
    /// environment variables, escape characters, git, shells, package managers, interpreters
    /// running inline code, and the operators that chain commands). The red marks are only a
    /// hint and cannot be complete: the user decides on the whole command.
    /// Without an answer within the time limit, or if Ask SEE stops the agent, the program
    /// is not run. Only one dialog is shown at a time: a second request waits until the first
    /// dialog is closed, so a click meant for one dialog cannot land on another; and the Run
    /// button reacts only a moment after the dialog has appeared (<see cref="RunButtonDelaySeconds"/>),
    /// so a click meant for another dialog of SEE at the same place cannot land on it either.
    /// A summary above the command names its length, the inserted code and its red parts, so
    /// that what matters is seen even if the rest must be scrolled to.
    /// </summary>
    internal static class RunConfirmation
    {
        /// <summary>How the user answered.</summary>
        internal enum Answer
        {
            /// <summary>The user pressed Run.</summary>
            Run,

            /// <summary>The user pressed Cancel or closed the dialog.</summary>
            Cancelled,

            /// <summary>The user did not answer within the time limit.</summary>
            NoAnswer,

            /// <summary>The agent was stopped (see <see cref="StopAll"/>) while the dialog was open.</summary>
            Stopped
        }

        /// <summary>
        /// Code that the agent inserts into a file of the program, e.g. the expressions of a probe.
        /// </summary>
        /// <param name="File">The file, as the agent named it.</param>
        /// <param name="Line">The line before which the code is inserted.</param>
        /// <param name="Expressions">The expressions that are evaluated there.</param>
        internal record InsertedCode(string File, int Line, IReadOnlyList<string> Expressions);

        /// <summary>The time limit for an answer if the request names none, in seconds.</summary>
        internal const int DefaultTimeoutSeconds = 60;

        /// <summary>The longest time limit a request may ask for, in seconds.</summary>
        internal const int MaxTimeoutSeconds = 120;

        /// <summary>Color of the risky parts of the command.</summary>
        private const string riskColor = "#FF5050";

        /// <summary>Color of the warning that is always shown.</summary>
        private const string warningColor = "#FFC040";

        /// <summary>
        /// The size of the dialog in canvas units (the UI canvas is scaled from 1920 x 1080); the
        /// prefab's size fits only three short lines.
        /// </summary>
        private static readonly Vector2 dialogSize = new(1100, 640);

        /// <summary>
        /// The shortest time a dialog that had to wait for another one is shown, in seconds; with
        /// less time left, it is not shown, and the answer is <see cref="Answer.NoAnswer"/>.
        /// </summary>
        internal const int MinimumShownSeconds = 10;

        /// <summary>
        /// How long a waiting dialog waits after the previous one was closed, in seconds: longer
        /// than the previous dialog fades out, so that a second click meant for it (e.g. a
        /// double click on Run) does not land on the next one while it is still invisible.
        /// </summary>
        private const float pauseBetweenDialogsSeconds = 1.5f;

        /// <summary>
        /// How long the Run button ignores clicks after the dialog has faded in, in seconds (see
        /// <see cref="ConfirmConfiguration.YesDelaySeconds"/>): a run dialog may appear at any time,
        /// e.g. just when the user clicks the confirm button of another dialog of SEE at the same place.
        /// </summary>
        internal const float RunButtonDelaySeconds = 1;

        /// <summary>Cancels the open and the waiting dialogs; used on the main thread only.</summary>
        private static readonly List<CancellationTokenSource> open = new();

        /// <summary>Whether a dialog is shown at the moment; used on the main thread only.</summary>
        private static bool showing;

        /// <summary>
        /// A line break as TextMeshPro shows it: besides CR LF, CR and LF also a vertical tab, a
        /// form feed, ETX, NEL and the Unicode line and paragraph separators. Text from the agent
        /// shows each of them as a visible mark, so that nothing can be hidden on lines of its own.
        /// </summary>
        private const string lineBreak = @"\r\n|[\r\n\v\f\u0003\u0085\u2028\u2029]";

        /// <summary>
        /// An operator that chains or connects commands, a line break (a command separator for
        /// sh), a word (an argument or path), or any other character.
        /// </summary>
        private static readonly Regex part =
            new(@"(?<op>&&|\|\||[|;&]|" + lineBreak + @")|(?<word>[^\s""'|&;<>\u0003]+)|(?<other>[\s\S])",
                RegexOptions.Compiled);

        /// <summary>Exactly one <see cref="lineBreak"/>.</summary>
        private static readonly Regex singleLineBreak = new("^(?:" + lineBreak + ")$", RegexOptions.Compiled);

        /// <summary>
        /// Programs that change a repository, delete files, reach the network, run further
        /// commands (shells) or install packages, without their extension.
        /// </summary>
        private static readonly HashSet<string> riskyPrograms = new(StringComparer.OrdinalIgnoreCase)
        {
            "git", "curl", "wget", "Invoke-WebRequest", "Invoke-RestMethod", "iwr", "irm", "ssh", "scp",
            "cmd", "powershell", "pwsh", "bash", "sh", "zsh", "wsl", "Start-Process", "Invoke-Expression", "iex",
            "del", "erase", "rd", "rmdir", "rm", "Remove-Item", "format", "reg", "setx", "schtasks", "icacls",
            "takeown", "runas", "certutil", "bitsadmin", "mshta", "rundll32", "regsvr32",
            "npm", "npx", "pnpm", "yarn", "pip", "pip3", "gem"
        };

        /// <summary>Extensions that a program may be called with, e.g. git.exe or git.cmd.</summary>
        private static readonly string[] programExtensions = { ".exe", ".cmd", ".bat", ".com", ".ps1", ".sh" };

        /// <summary>Interpreters that run code given as an argument with <see cref="inlineCodeOptions"/>.</summary>
        private static readonly HashSet<string> interpreters = new(StringComparer.OrdinalIgnoreCase)
        {
            "python", "python3", "py", "node", "ruby", "perl", "php", "deno", "bun"
        };

        /// <summary>The options of <see cref="interpreters"/> that run the next argument as code.</summary>
        private static readonly HashSet<string> inlineCodeOptions = new(StringComparer.Ordinal)
        {
            "-c", "-e", "-E", "--eval", "-p", "--print", "-r"
        };

        /// <summary>Shows the dialog and waits for the answer; must run on the main thread.</summary>
        /// <param name="requestedBy">What wants to run the command, e.g. "probe_run".</param>
        /// <param name="command">The exact command.</param>
        /// <param name="workingDirectory">The folder the command runs in.</param>
        /// <param name="copyOf">The project folder <paramref name="workingDirectory"/> is a
        /// disposable copy of, or null.</param>
        /// <param name="insertedCode">The code the agent inserts into the program, or null.</param>
        /// <param name="timeoutSeconds">The time limit for an answer, including the time spent waiting
        /// for another dialog to close; clamped to 1..<see cref="MaxTimeoutSeconds"/>.</param>
        /// <param name="trusted">Further files and folders whose paths are not shown in red, or null.</param>
        /// <param name="settings">Further settings the program is started with (e.g. environment
        /// variables), as name and value, or null.</param>
        /// <returns>The answer.</returns>
        internal static async UniTask<Answer> AskAsync(string requestedBy, string command, string workingDirectory,
                                                       string copyOf, IReadOnlyList<InsertedCode> insertedCode,
                                                       int timeoutSeconds, IReadOnlyCollection<string> trusted = null,
                                                       IReadOnlyList<(string name, string value)> settings = null)
        {
            timeoutSeconds = Math.Clamp(timeoutSeconds, 1, MaxTimeoutSeconds);
            using CancellationTokenSource stop = new();
            using CancellationTokenSource timeout = new();
            using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(stop.Token, timeout.Token);
            // CancelAfterSlim counts on the main thread, so the dialog is closed there.
            // Disposed before timeout, so it cannot fire on a disposed source.
            using IDisposable timer = timeout.CancelAfterSlim(TimeSpan.FromSeconds(timeoutSeconds), DelayType.Realtime);
            float started = Time.realtimeSinceStartup;
            open.Add(stop);
            try
            {
                // One dialog at a time (see the class comment); the time limit runs meanwhile.
                bool waited;
                try
                {
                    waited = await TakeTurnAsync(either.Token);
                }
                catch (OperationCanceledException)
                {
                    return stop.IsCancellationRequested ? Answer.Stopped : Answer.NoAnswer;
                }
                try
                {
                    int secondsLeft = timeoutSeconds;
                    if (waited)
                    {
                        secondsLeft = timeoutSeconds - (int)Math.Ceiling(Time.realtimeSinceStartup - started);
                        if (secondsLeft < Math.Min(MinimumShownSeconds, timeoutSeconds))
                        {
                            return Answer.NoAnswer;
                        }
                    }
                    ConfirmResult result = await ConfirmDialog.ConfirmWithResultAsync(Configuration(
                        Describe(requestedBy, command, workingDirectory, copyOf, insertedCode, secondsLeft, IsWindows,
                                 trusted, settings)),
                        either.Token);
                    if (result == ConfirmResult.Confirmed)
                    {
                        return Answer.Run;
                    }
                    return stop.IsCancellationRequested ? Answer.Stopped
                        : timeout.IsCancellationRequested ? Answer.NoAnswer
                        : Answer.Cancelled;
                }
                finally
                {
                    ReleaseTurn();
                }
            }
            finally
            {
                open.Remove(stop);
            }
        }

        /// <summary>The configuration of the dialog with the given description.</summary>
        /// <param name="description">The text of the dialog (see <see cref="Describe"/>).</param>
        /// <returns>The configuration.</returns>
        internal static ConfirmConfiguration Configuration(string description) =>
            new(description, Title: "Run a program?", YesText: "Run", NoText: "Cancel", Size: dialogSize,
                YesDelaySeconds: RunButtonDelaySeconds);

        /// <summary>Whether a dialog is open or waits to be shown.</summary>
        internal static bool IsAsking => open.Count > 0;

        /// <summary>
        /// Closes all open dialogs without running their commands, e.g. because Ask SEE stopped
        /// the agent. Must be called on the main thread.
        /// </summary>
        internal static void StopAll()
        {
            foreach (CancellationTokenSource source in open.ToArray())
            {
                source.Cancel();
            }
        }

        /// <summary>
        /// Lets <see cref="StopAll"/> cancel <paramref name="source"/> as well, until the result is
        /// disposed: for another consent dialog that the agent asked for (e.g. the installation of the
        /// debug adapter). Meanwhile <see cref="IsAsking"/> is true. Used on the main thread only.
        /// </summary>
        /// <param name="source">Cancels the other dialog.</param>
        /// <returns>Ends the registration when disposed.</returns>
        internal static IDisposable StopWith(CancellationTokenSource source)
        {
            open.Add(source);
            return new Registration(() => open.Remove(source));
        }

        /// <summary>Runs an action once, when disposed.</summary>
        private sealed class Registration : IDisposable
        {
            /// <summary>The action, or null once it has run.</summary>
            private Action action;

            /// <summary>Constructor.</summary>
            /// <param name="action">The action to run when disposed.</param>
            internal Registration(Action action) => this.action = action;

            /// <summary>Runs the action unless it has run already.</summary>
            public void Dispose()
            {
                action?.Invoke();
                action = null;
            }
        }

        /// <summary>Whether SEE runs on Windows, where "/x" is usually an option and not a path.</summary>
        private static bool IsWindows => Application.platform is RuntimePlatform.WindowsEditor or RuntimePlatform.WindowsPlayer;

        /// <summary>The text of the dialog (TextMeshPro rich text).</summary>
        /// <param name="requestedBy">What wants to run the command.</param>
        /// <param name="command">The exact command.</param>
        /// <param name="workingDirectory">The folder the command runs in.</param>
        /// <param name="copyOf">The project folder that <paramref name="workingDirectory"/> is a copy of, or null.</param>
        /// <param name="insertedCode">The code the agent inserts into the program, or null.</param>
        /// <param name="timeoutSeconds">The time limit for an answer.</param>
        /// <param name="windows">Whether the command runs on Windows.</param>
        /// <param name="trusted">Further files and folders whose paths are not shown in red, or null.</param>
        /// <param name="settings">Further settings the program is started with, as name and value, or null.</param>
        /// <returns>The rich text.</returns>
        internal static string Describe(string requestedBy, string command, string workingDirectory, string copyOf,
                                        IReadOnlyList<InsertedCode> insertedCode, int timeoutSeconds, bool windows,
                                        IReadOnlyCollection<string> trusted = null,
                                        IReadOnlyList<(string name, string value)> settings = null)
        {
            bool hasCode = insertedCode != null && insertedCode.Any(code => code.Expressions.Count > 0);
            StringBuilder text = new();
            text.Append("The AI agent (").Append(Plain(requestedBy)).Append(") wants to run ")
                .Append(hasCode ? "this command and the probes it inserts" : "this command").Append(".\n")
                .Append($"<color={warningColor}><b>They run with your user rights: they can read, change or delete "
                        + "any of your files" + (string.IsNullOrEmpty(copyOf) ? "" : ", not only the copy,")
                        + " and use the network. Click Run only if you understand all of it.</b></color>\n\n");
            string highlighted = HighlightRedParts(command, workingDirectory, windows, out List<string> redParts, trusted);
            text.Append(Summary(command, insertedCode, redParts, copyOf)).Append("\n\n")
                .Append("Command:\n<b>").Append(highlighted)
                .Append("</b>\n\nin ").Append(Plain(Visible(workingDirectory ?? "")));
            if (!string.IsNullOrEmpty(copyOf))
            {
                text.Append("\n(a disposable copy of ").Append(Plain(Visible(copyOf))).Append(')');
            }
            if (settings is { Count: > 0 })
            {
                text.Append("\n\nwith these settings:");
                foreach ((string name, string value) in settings)
                {
                    text.Append("\n    ").Append(Plain(Visible(name))).Append(": <b>").Append(Plain(Visible(value ?? "")))
                        .Append("</b>");
                }
            }
            if (hasCode)
            {
                // probe_run accepts only expressions that read values (probe_check.py); the dialog still
                // shows each one literally, so that the user sees what runs in the program.
                text.Append("\n\nProbes inserted into the copy, which run as part of the program. They may only "
                            + "read values, but reading can run the program's own code (e.g. a property):");
                foreach (InsertedCode code in insertedCode.Where(code => code.Expressions.Count > 0))
                {
                    text.Append("\n").Append(Plain(Visible(code.File))).Append(", before line ").Append(code.Line).Append(':');
                    foreach (string expression in code.Expressions)
                    {
                        text.Append("\n    <b>").Append(Plain(Visible(expression))).Append("</b>");
                    }
                }
            }
            text.Append($"\n\nWithout an answer within {timeoutSeconds} s, nothing is run.");
            return text.ToString();
        }

        /// <summary>The most red parts <see cref="Summary"/> lists.</summary>
        private const int maxListedRedParts = 10;

        /// <summary>
        /// A summary shown above the command, so that what matters is on the first screen even if
        /// the rest must be scrolled to: how long the command is, how much code is inserted, and
        /// the red parts of the command (each once, at most <see cref="maxListedRedParts"/>).
        /// </summary>
        /// <param name="command">The command.</param>
        /// <param name="insertedCode">The inserted code, or null.</param>
        /// <param name="redParts">The red parts of the command (see <see cref="HighlightRedParts"/>).</param>
        /// <param name="copyOf">The project folder the command's folder is a copy of, or null.</param>
        /// <returns>The rich text of the summary.</returns>
        internal static string Summary(string command, IReadOnlyList<InsertedCode> insertedCode,
                                       IReadOnlyList<string> redParts, string copyOf = null)
        {
            int length = (command ?? "").Length;
            StringBuilder text = new($"<b>In short:</b> a command of {length} character{(length == 1 ? "" : "s")}");
            int places = insertedCode?.Count(code => code.Expressions.Count > 0) ?? 0;
            if (places > 0)
            {
                int expressions = insertedCode.Sum(code => code.Expressions.Count);
                text.Append($", and {expressions} inserted expression{(expressions == 1 ? "" : "s")} at {places} "
                            + $"place{(places == 1 ? "" : "s")}");
            }
            text.Append('.');
            List<string> distinct = redParts.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (distinct.Count > 0)
            {
                text.Append($" Red parts of the command (scroll to see each in place): ")
                    .Append(string.Join(", ", distinct.Take(maxListedRedParts)
                                                      .Select(red => $"<color={riskColor}>{Plain(red)}</color>")));
                if (distinct.Count > maxListedRedParts)
                {
                    text.Append($" and {distinct.Count - maxListedRedParts} more");
                }
                text.Append($". <color={riskColor}>Red</color> marks parts that often reach outside "
                            + (string.IsNullOrEmpty(copyOf) ? "its folder" : "the copy")
                            + "; parts that are not red are not necessarily safe.");
            }
            return text.ToString();
        }

        /// <summary>
        /// Waits until no other dialog that asks the user for consent (run dialogs and others that
        /// take their turn here, e.g. the installation of the debug adapter) is shown, and takes
        /// the turn: one such dialog at a time, so that a click meant for one cannot land on the
        /// next. After waiting for another dialog, it waits a little longer while that one fades
        /// out. Whoever got the turn must call <see cref="ReleaseTurn"/> once its dialog is closed.
        /// Used on the main thread only.
        /// </summary>
        /// <param name="token">Cancels waiting; the turn is not taken then.</param>
        /// <returns>Whether it had to wait for another dialog.</returns>
        /// <exception cref="OperationCanceledException">If <paramref name="token"/> was cancelled.</exception>
        internal static async UniTask<bool> TakeTurnAsync(CancellationToken token)
        {
            if (!showing)
            {
                showing = true;
                return false;
            }
            await UniTask.WaitUntil(() => !showing, PlayerLoopTiming.Update, token);
            showing = true;
            try
            {
                await UniTask.Delay(TimeSpan.FromSeconds(pauseBetweenDialogsSeconds), DelayType.Realtime,
                                    cancellationToken: token);
            }
            catch (OperationCanceledException)
            {
                showing = false;
                throw;
            }
            return true;
        }

        /// <summary>Gives back the turn taken with <see cref="TakeTurnAsync"/>.</summary>
        internal static void ReleaseTurn() => showing = false;

        /// <summary>
        /// <paramref name="expression"/> on one line: each <see cref="lineBreak"/> is shown as a
        /// visible mark, so that no part of it can be hidden on lines that look like the dialog's
        /// own text, or far below it.
        /// </summary>
        /// <param name="expression">An expression.</param>
        /// <returns>The expression on one line.</returns>
        internal static string Visible(string expression) =>
            Regex.Replace(expression, lineBreak, " [line break] ");

        /// <summary>
        /// <paramref name="command"/> as rich text with its risky parts in red; see the class comment.
        /// </summary>
        /// <param name="command">The command.</param>
        /// <param name="workingDirectory">The folder the command runs in; paths inside it are not risky.</param>
        /// <param name="windows">Whether the command runs on Windows.</param>
        /// <param name="risky">Whether any part is red.</param>
        /// <param name="trusted">Further files and folders whose paths are not risky, or null.</param>
        /// <returns>The rich text; everything but the color tags is shown literally.</returns>
        internal static string Highlight(string command, string workingDirectory, bool windows, out bool risky,
                                         IReadOnlyCollection<string> trusted = null)
        {
            string result = HighlightRedParts(command, workingDirectory, windows, out List<string> redParts, trusted);
            risky = redParts.Count > 0;
            return result;
        }

        /// <summary>
        /// <paramref name="command"/> as rich text with its risky parts in red; see the class comment.
        /// </summary>
        /// <param name="command">The command.</param>
        /// <param name="workingDirectory">The folder the command runs in; paths inside it are not risky.</param>
        /// <param name="windows">Whether the command runs on Windows.</param>
        /// <param name="redParts">The parts shown in red, in their order, as shown (e.g. "[line break]").</param>
        /// <param name="trusted">Further files and folders whose paths are not risky, or null.</param>
        /// <returns>The rich text; everything but the color tags is shown literally.</returns>
        internal static string HighlightRedParts(string command, string workingDirectory, bool windows,
                                                 out List<string> redParts, IReadOnlyCollection<string> trusted = null)
        {
            List<string> safe = new() { workingDirectory };
            if (trusted != null)
            {
                safe.AddRange(trusted);
            }
            StringBuilder result = new();
            StringBuilder plain = new();
            redParts = new List<string>();
            // The program of the current command: the first word after the start or an operator.
            string program = null;
            foreach (Match match in part.Matches(command ?? ""))
            {
                bool isRisky;
                if (match.Groups["op"].Success)
                {
                    isRisky = true;
                    program = null;
                }
                else if (match.Groups["word"].Success)
                {
                    isRisky = IsRiskyWord(match.Value, safe, windows)
                        || (program == null && riskyPrograms.Contains(ProgramName(match.Value)))
                        || (program != null && interpreters.Contains(program) && inlineCodeOptions.Contains(match.Value));
                    program ??= ProgramName(match.Value);
                }
                else
                {
                    isRisky = false;
                }
                if (!isRisky)
                {
                    plain.Append(match.Value);
                    continue;
                }
                result.Append(Plain(plain.ToString()));
                plain.Clear();
                // A line break is shown as a visible mark: it separates commands like ';'.
                string shown = singleLineBreak.IsMatch(match.Value) ? " [line break] " : match.Value;
                redParts.Add(shown.Trim());
                result.Append($"<color={riskColor}>").Append(Plain(shown)).Append("</color>");
            }
            result.Append(Plain(plain.ToString()));
            return result.ToString();
        }

        /// <summary>
        /// The name of the program <paramref name="word"/> calls: without its folder and without
        /// one of the <see cref="programExtensions"/>.
        /// </summary>
        /// <param name="word">A word of a command.</param>
        /// <returns>The program name.</returns>
        private static string ProgramName(string word)
        {
            string name = word[(word.LastIndexOfAny(new[] { '/', '\\' }) + 1)..];
            string extension = programExtensions.FirstOrDefault(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));
            return extension == null ? name : name[..^extension.Length];
        }

        /// <summary>
        /// Whether <paramref name="word"/> (a part of a command without blanks, quotes or
        /// operators) is a risky program, contains an escape character or an environment variable,
        /// or is a path that may lead outside <paramref name="safe"/>.
        /// </summary>
        /// <param name="word">The word.</param>
        /// <param name="safe">The folder the command runs in and the trusted files and folders;
        /// null entries are ignored.</param>
        /// <param name="windows">Whether the command runs on Windows.</param>
        /// <returns>Whether the word is risky.</returns>
        internal static bool IsRiskyWord(string word, IReadOnlyCollection<string> safe, bool windows)
        {
            // A risky program also as an argument (e.g. of cmd /c); a path such as src/format is
            // checked as a path only, unless it is the command's program (see Highlight).
            if (word.IndexOfAny(new[] { '/', '\\' }) < 0 && riskyPrograms.Contains(ProgramName(word)))
            {
                return true;
            }
            // ^ (cmd) and ` (PowerShell) are escape characters: g^it runs git.
            if (word.Contains('^') || word.Contains('`'))
            {
                return true;
            }
            // An environment variable or a substitution may stand for any path or command.
            if (Regex.IsMatch(word, @"%[^%\s]+%|\$env:|\$\{|\$\(|\$[A-Za-z_]", RegexOptions.IgnoreCase))
            {
                return true;
            }
            if (Regex.IsMatch(word, @"(^|[\\/=:])\.\.([\\/]|$)"))
            {
                return true; // leads to a parent folder
            }
            // A path may also follow an option, as in --output=C:\x or -o:/x.
            int separator = word.IndexOfAny(new[] { '=', ':' }, 1);
            string[] candidates = separator > 0 && !Regex.IsMatch(word, "^[A-Za-z]:")
                ? new[] { word, word[(separator + 1)..] }
                : new[] { word };
            foreach (string candidate in candidates)
            {
                if (IsAbsolutePath(candidate, windows) && !safe.Any(folder => IsInside(candidate, folder, windows)))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Whether <paramref name="path"/> is absolute (or starts at the home folder).</summary>
        /// <param name="path">The path.</param>
        /// <param name="windows">Whether the command runs on Windows: there "/x" without a further
        /// separator is an option of a program (e.g. "dir /s"), not a path.</param>
        /// <returns>Whether it is absolute.</returns>
        private static bool IsAbsolutePath(string path, bool windows)
        {
            if (Regex.IsMatch(path, @"^([A-Za-z]:[\\/]|\\\\|~([\\/]|$))"))
            {
                return true;
            }
            return path.StartsWith("/") && (!windows || path.IndexOf('/', 1) > 0);
        }

        /// <summary>Whether the absolute <paramref name="path"/> lies inside <paramref name="folder"/>.</summary>
        /// <param name="path">An absolute path.</param>
        /// <param name="folder">An absolute folder, or null.</param>
        /// <param name="windows">Whether paths are compared without case.</param>
        /// <returns>Whether it lies inside; false if either cannot be resolved.</returns>
        private static bool IsInside(string path, string folder, bool windows)
        {
            if (string.IsNullOrEmpty(folder) || path.StartsWith("~"))
            {
                return false;
            }
            try
            {
                string full = Normalize(Path.GetFullPath(path));
                string root = Normalize(Path.GetFullPath(folder)).TrimEnd('/') + "/";
                StringComparison comparison = windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                return (full + "/").StartsWith(root, comparison);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }

            static string Normalize(string p) => p.Replace('\\', '/');
        }

        /// <summary>
        /// <paramref name="text"/> for TextMeshPro, shown literally: inside a noparse tag, whose
        /// end cannot be faked, because a zero-width space is put between each '&lt;' and '/'.
        /// Nothing in it can be invisible or push the rest of the text out of sight: characters
        /// that show nothing are written as their code (see <see cref="ShowInvisible"/>), a run
        /// of three or more spaces as a mark ("[40 spaces]"), and a run of tabs, at which
        /// TextMeshPro breaks lines, as a mark ("[tab]", "[3 tabs]").
        /// </summary>
        /// <param name="text">Any text.</param>
        /// <returns>The rich text.</returns>
        internal static string Plain(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return "";
            }
            string shown = spaces.Replace(ShowInvisible(text), m => $" [{m.Length} spaces] ");
            shown = tabs.Replace(shown, m => m.Length == 1 ? " [tab] " : $" [{m.Length} tabs] ");
            return "<noparse>" + shown.Replace("</", "<\u200B/") + "</noparse>";
        }

        /// <summary>A run of tabs.</summary>
        private static readonly Regex tabs = new("\t+", RegexOptions.Compiled);

        /// <summary>A run of at least three spaces.</summary>
        private static readonly Regex spaces = new(" {3,}", RegexOptions.Compiled);

        /// <summary>
        /// <paramref name="text"/> with each character that shows nothing, or something it is not,
        /// written as its code, e.g. "[U+202E]", and a run of the same such character as one mark,
        /// e.g. "[40 x U+00A0]". These are control characters other than tab (tabs are marked by
        /// <see cref="Plain"/>), format characters (zero-width spaces and joiners, the word joiner,
        /// the byte order mark, the soft hyphen and the bidirectional controls such as U+202E,
        /// which could make text look reversed), private-use, unassigned and lone surrogate code
        /// points, spaces other than U+0020 (e.g. the no-break space, which separates nothing in a
        /// shell), line and paragraph separators, and combining marks on an ASCII letter that do
        /// not form one character with it (e.g. a slash through "r"); so "u" with a combining
        /// diaeresis (as in a path from macOS) stays "ü", and marks of other scripts stay as they are.
        /// </summary>
        /// <param name="text">Any text.</param>
        /// <returns>The text with marks.</returns>
        internal static string ShowInvisible(string text)
        {
            StringBuilder result = new(text.Length);
            string lastMarked = null;
            int repeated = 0;
            int baseStart = -1; // where the ASCII letter starts that the following combining marks belong to
            for (int i = 0; i < text.Length;)
            {
                int length = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]) ? 2 : 1;
                UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(text, i);
                int codePoint = length == 2 ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
                bool isMark = category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark;
                bool invisible = category switch
                {
                    UnicodeCategory.Control => text[i] != '\t',
                    UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned
                        or UnicodeCategory.Surrogate or UnicodeCategory.LineSeparator
                        or UnicodeCategory.ParagraphSeparator => true,
                    UnicodeCategory.SpaceSeparator => text[i] != ' ',
                    _ => isMark && baseStart >= 0
                         && text[baseStart..(i + length)].Normalize(NormalizationForm.FormC).Length > 1
                };
                if (!isMark)
                {
                    baseStart = codePoint < 128 && char.IsLetterOrDigit(text[i]) ? i : -1;
                }
                string mark = invisible ? $"U+{codePoint:X4}" : null;
                if (mark != null && mark == lastMarked)
                {
                    repeated++;
                }
                else
                {
                    Flush();
                    if (mark == null)
                    {
                        result.Append(text, i, length);
                    }
                    lastMarked = mark;
                    repeated = mark == null ? 0 : 1;
                }
                i += length;
            }
            Flush();
            return result.ToString();

            void Flush()
            {
                if (lastMarked != null)
                {
                    result.Append(repeated == 1 ? $"[{lastMarked}]" : $"[{repeated} x {lastMarked}]");
                }
                lastMarked = null;
            }
        }
    }
}
#endif
