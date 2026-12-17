#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using Newtonsoft.Json.Linq;
using SEE.Game.City;
using SEE.Graphs;
using SEE.UI.DebugAdapterProtocol;
using SEE.UI.DebugAdapterProtocol.DebugAdapter;
using StackFrame = Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages.StackFrame;

namespace SEE.Tools.AI
{
    /// <summary>
    /// The debugger tools of <see cref="AgentCommandServer"/>: they observe and control SEE's
    /// existing debug session (<see cref="DebugAdapterProtocolSession"/>) and set breakpoints
    /// through <see cref="DebugBreakpointManager"/>, like the code window does.
    ///
    /// The user starts the session with SEE's Run button. Continue and step only send the
    /// request and return immediately; <see cref="Status"/> tells where the debuggee stopped.
    /// Stack frames and variables are those fetched by the session at the last stop.
    /// All methods run on the main thread.
    /// </summary>
    internal class AgentDebugger
    {
        /// <summary>Values longer than this are cut.</summary>
        private const int maxValueLength = 200;

        /// <summary>Maps source locations onto nodes.</summary>
        private readonly SourceLocator sourceLocator;

        /// <summary>Creates the debugger tools.</summary>
        /// <param name="sourceLocator">Maps source locations onto nodes.</param>
        internal AgentDebugger(SourceLocator sourceLocator)
        {
            this.sourceLocator = sourceLocator;
        }

        /// <summary>
        /// Whether a session runs, whether the debuggee is paused, where, and why; plus all breakpoints.
        /// </summary>
        /// <param name="focus">Whether to focus the building of the current location.</param>
        /// <returns>The JSON answer; ok also if there is no session.</returns>
        internal JObject Status(bool focus)
        {
            DebugAdapterProtocolSession session = DebugAdapterProtocolManager.ActiveSession;
            JObject result = new()
            {
                ["ok"] = true,
                ["session"] = session != null,
                ["adapter"] = AdapterState(),
                ["breakpoints"] = new JArray(DebugAdapterProtocolSession.AllBreakpoints()
                                                 .Select(b => new JObject { ["file"] = b.path, ["line"] = b.line }))
            };
            if (session == null)
            {
                result["message"] = "No debug session. The user starts one with the Run button of SEE's debugger; "
                                    + "breakpoints set now are sent when it starts.";
                return result;
            }
            result["running"] = session.IsDebuggeeRunning;
            result["request_pending"] = session.ExecutionPending;
            if (!session.IsReady)
            {
                result["message"] = "The debug session is starting.";
                return result;
            }
            if (!session.Launched)
            {
                // Before the launch, IsDebuggeeRunning is false, but nothing has stopped yet.
                if (session.LaunchError != null)
                {
                    result["launch_error"] = session.LaunchError;
                    result["message"] = $"The debug adapter could not launch the program: {session.LaunchError}";
                }
                else
                {
                    result["message"] = "The program is being launched. Call debug_status again.";
                }
                return result;
            }
            if (session.ExecutionPending)
            {
                result["message"] = "A continue or step request is being processed; the state of the previous "
                                    + "stop is outdated. Ask again.";
                return result;
            }
            if (session.LastExecutionError != null)
            {
                result["last_request_error"] = session.LastExecutionError;
            }
            if (session.IsDebuggeeRunning)
            {
                result["message"] = "The debuggee is running (not stopped at a breakpoint).";
                return result;
            }
            result["stop_reason"] = session.LastStopReason;
            result["thread_id"] = session.ThreadId;
            result["state_fetched"] = session.StateFetched;
            if (session.FetchError != null)
            {
                result["fetch_error"] = session.FetchError;
                result["message"] = $"The debuggee has stopped, but its state is unknown: {session.FetchError}";
                return result;
            }
            if (!session.StateFetched)
            {
                result["message"] = "The debuggee has stopped; its state is still being fetched. Ask again.";
                return result;
            }

            int index = session.StackFrames.ToList().FindIndex(frame => frame.Source != null);
            if (index < 0)
            {
                result["message"] = $"Stopped ({session.LastStopReason}), but no stack frame has source code.";
                return result;
            }
            JObject location = DescribeFrame(session.StackFrames[index], index);
            result["location"] = location;
            string message = $"Stopped ({session.LastStopReason}) in {location["function"]} at "
                             + $"{location["file"]}:{location["line"]}.";
            string focusId = (string)location["focus_id"];
            if (focus && focusId != null)
            {
                message += " " + AgentCityEffects.Instance.Focus(focusId).Message;
            }
            result["message"] = message;
            return result;
        }

        /// <summary>
        /// Sets or removes a breakpoint through <see cref="DebugBreakpointManager"/>; the session
        /// (if any) sends it to the debug adapter, and code windows show it.
        /// </summary>
        /// <param name="file">Absolute path, or a path a node of a city is declared in.</param>
        /// <param name="line">The line (1-based).</param>
        /// <param name="add">Whether to set (true) or remove (false) the breakpoint.</param>
        /// <returns>The JSON answer.</returns>
        internal JObject SetBreakpoint(string file, int? line, bool add)
        {
            if (string.IsNullOrWhiteSpace(file) || line is not > 0)
            {
                return AgentCommandServer.Error("A breakpoint needs file and line (at least 1).");
            }
            if (!TryAbsolutePath(file, line.Value, out string path, out string problem))
            {
                return AgentCommandServer.Error(problem);
            }
            // Checked before anything changes: code windows showing the file assume that
            // a breakpoint lies within it. Removing is allowed anywhere, so a breakpoint left
            // behind a file that became shorter can still be removed.
            // path uses '\' like the code window's breakpoint keys; the file is read with the
            // separator of the platform.
            if (add && !TryCheckLine(path.Replace('\\', Path.DirectorySeparatorChar), line.Value, out problem))
            {
                return AgentCommandServer.Error(problem);
            }
            bool changed = DebugBreakpointManager.SetBreakpoint(path, line.Value, add);
            string what = $"{path}:{line}";
            string message = add
                ? changed ? $"Breakpoint set at {what}." : $"There already is a breakpoint at {what}."
                : changed ? $"Breakpoint at {what} removed." : $"There is no breakpoint at {what}.";
            if (changed)
            {
                message += DebugAdapterProtocolManager.ActiveSession != null
                    ? " It was sent to the debug adapter."
                    : " It is sent to the debug adapter when a debug session starts.";
            }
            return new() { ["ok"] = true, ["message"] = message, ["file"] = path, ["line"] = line.Value };
        }

        /// <summary>
        /// Fills the launch configuration of the .NET debug adapter (netcoredbg) and starts a
        /// debug session, like the user would with the launch dialog and the Run button.
        /// The program is started only after the user has allowed it in SEE's dialog (see
        /// <see cref="RunConfirmation"/>), which shows the program, its arguments and its working
        /// directory. Returns once the session is created; it initializes during the next frames.
        /// Must run on the main thread.
        /// </summary>
        /// <param name="adapterName">Name of the debug adapter; only "Netcore" (the default) can be
        /// configured by the agent.</param>
        /// <param name="program">The program's dll: absolute, or relative to <paramref name="cwd"/>.</param>
        /// <param name="cwd">Working directory of the program; default: the folder of the program.</param>
        /// <param name="arguments">The program arguments.</param>
        /// <param name="stopAtEntry">Whether to stop at the first line of the program.</param>
        /// <returns>The JSON answer.</returns>
        internal async UniTask<JObject> StartAsync(string adapterName, string program, string cwd,
                                                   IList<string> arguments, bool stopAtEntry)
        {
            NetCoreDebugAdapter adapter = DebugAdapterProtocolManager.NetCoreAdapter;
            if (!string.IsNullOrWhiteSpace(adapterName)
                && !string.Equals(adapterName.Trim(), adapter.Name, System.StringComparison.OrdinalIgnoreCase))
            {
                return AgentCommandServer.Error($"Only the '{adapter.Name}' adapter (netcoredbg, for .NET programs) can be "
                                                + "started by the agent; ask the user to start other adapters with SEE's Run button.");
            }
            if (DebugAdapterProtocolManager.ActiveSession != null)
            {
                return AgentCommandServer.Error("A debug session is already running; use debug_status.");
            }
            if (string.IsNullOrWhiteSpace(program))
            {
                return AgentCommandServer.Error("debug_start needs program: the dll of the built .NET program "
                                                + "(e.g. bin/Debug/net8.0/App.dll).");
            }
            if (!string.IsNullOrWhiteSpace(cwd) && !Path.IsPathRooted(cwd))
            {
                return AgentCommandServer.Error($"cwd must be an absolute path, got '{cwd}'.");
            }
            if (!Path.IsPathRooted(program) && string.IsNullOrWhiteSpace(cwd))
            {
                return AgentCommandServer.Error("program must be absolute unless cwd is given.");
            }
            string programPath;
            string workingDirectory;
            try
            {
                programPath = Path.GetFullPath(Path.IsPathRooted(program) || string.IsNullOrWhiteSpace(cwd)
                                                   ? program : Path.Combine(cwd, program));
                workingDirectory = Path.GetFullPath(string.IsNullOrWhiteSpace(cwd) ? Path.GetDirectoryName(programPath) : cwd);
            }
            catch (System.Exception e) when (e is System.ArgumentException or System.NotSupportedException or PathTooLongException)
            {
                return AgentCommandServer.Error($"Invalid path: {e.Message}");
            }
            if (!File.Exists(programPath))
            {
                return AgentCommandServer.Error($"Program not found: {programPath}. Build the project first.");
            }
            if (!programPath.EndsWith(".dll", System.StringComparison.OrdinalIgnoreCase))
            {
                return AgentCommandServer.Error($"netcoredbg launches the program's .dll, not '{Path.GetFileName(programPath)}'.");
            }
            if (!Directory.Exists(workingDirectory))
            {
                return AgentCommandServer.Error($"Working directory not found: {workingDirectory}");
            }
            if (!DebugAdapterInstaller.IsInstalled(adapter))
            {
                return AgentCommandServer.Error($"The debug adapter netcoredbg is found neither in {adapter.AdapterWorkingDirectory} nor on PATH. "
                                                + "Call debug_install_adapter; SEE then asks the user for consent.");
            }

            // The program and the project of its city are what the user debugs: red there would be
            // shown for every debug_start and so mean nothing.
            AbstractSEECity programCity = CityContaining(programPath);
            List<string> trusted = new() { programPath };
            if (programCity != null)
            {
                trusted.Add(SourceLocator.SourceDirectoryOf(programCity));
            }
            RunConfirmation.Answer answer = await RunConfirmation.AskAsync(
                "debug_start: the debugger netcoredbg starts this .NET program",
                CommandLine(programPath, arguments), workingDirectory, null, RunConfirmation.DefaultTimeoutSeconds,
                trusted);
            if (answer != RunConfirmation.Answer.Run)
            {
                (string name, string reason) = answer switch
                {
                    RunConfirmation.Answer.Cancelled => ("cancelled", "The user cancelled in SEE, so the program was not "
                                                                      + "started. Do not start it again unless the user asks."),
                    RunConfirmation.Answer.NoAnswer => ("no_answer", "The user did not answer SEE's dialog in time, so "
                                                                     + "the program was not started."),
                    _ => ("stopped", "The question was stopped while SEE asked the user; the program was not started.")
                };
                JObject refused = AgentCommandServer.Error(reason);
                refused["run"] = false;
                refused["answer"] = name;
                return refused;
            }
            // The user may have started a session with the Run button while the dialog was open.
            if (DebugAdapterProtocolManager.ActiveSession != null)
            {
                return AgentCommandServer.Error("A debug session was started while SEE asked the user; use debug_status.");
            }

            adapter.ConfigureLaunch(programPath, workingDirectory, arguments, stopAtEntry);
            AbstractSEECity city = CityContaining(programPath) ?? CityContaining(workingDirectory);
            if (!DebugAdapterProtocolManager.TryStart(adapter, city, out string problem))
            {
                return AgentCommandServer.Error(problem);
            }
            return new()
            {
                ["ok"] = true,
                ["message"] = $"Debug session starting for {programPath}"
                              + (stopAtEntry ? " (stops at entry)" : "")
                              + ". Breakpoints already set are sent to it. Call debug_status to see when it stops.",
                ["program"] = programPath,
                ["cwd"] = workingDirectory,
                ["city"] = city != null ? city.name : null
            };
        }

        /// <summary>
        /// Asks the user in SEE whether to install the .NET debug adapter netcoredbg (pinned
        /// version, SHA256-checked) and installs it if they agree. Returns at once.
        /// </summary>
        /// <returns>The JSON answer; the outcome is reported by <see cref="Status"/>.</returns>
        internal JObject InstallAdapter()
        {
            NetCoreDebugAdapter adapter = DebugAdapterProtocolManager.NetCoreAdapter;
            if (DebugAdapterInstaller.IsInstalled(adapter))
            {
                return new() { ["ok"] = true, ["message"] = $"netcoredbg is already installed: {adapter.AdapterExecutablePath()}." };
            }
            if (!DebugAdapterInstaller.IsBusy)
            {
                DebugAdapterInstaller.AskAndInstallAsync(adapter, "The AI agent (Ask SEE)").Forget();
            }
            return new()
            {
                ["ok"] = true,
                ["message"] = $"SEE asks the user whether to install netcoredbg {DebugAdapterPackage.Version}. "
                              + "Nothing is installed without their consent. Call debug_status to see the outcome "
                              + "(adapter.install_state).",
                ["install_state"] = DebugAdapterInstaller.State.ToString()
            };
        }

        /// <summary>Whether the .NET debug adapter is installed and how its installation stands.</summary>
        /// <returns>JSON with installed, folder, install_state and install_message.</returns>
        private static JObject AdapterState()
        {
            NetCoreDebugAdapter adapter = DebugAdapterProtocolManager.NetCoreAdapter;
            return new()
            {
                ["name"] = adapter.Name,
                ["installed"] = DebugAdapterInstaller.IsInstalled(adapter),
                ["folder"] = adapter.AdapterWorkingDirectory,
                ["install_state"] = DebugAdapterInstaller.State.ToString(),
                ["install_message"] = DebugAdapterInstaller.Message
            };
        }

        /// <summary>
        /// The program and its arguments as one line for the confirmation dialog; arguments with
        /// blanks or quotes are quoted, so the user sees where each one ends.
        /// </summary>
        /// <param name="programPath">The program.</param>
        /// <param name="arguments">The arguments, or null.</param>
        /// <returns>The line.</returns>
        internal static string CommandLine(string programPath, IList<string> arguments)
        {
            return string.Join(" ", new[] { programPath }.Concat(arguments ?? new List<string>()).Select(Quote));

            static string Quote(string part) =>
                part.Length > 0 && !part.Any(c => char.IsWhiteSpace(c) || c == '"')
                    ? part
                    : "\"" + part.Replace("\"", "\\\"") + "\"";
        }

        /// <summary>The city whose source code directory contains <paramref name="path"/>, or null.</summary>
        /// <param name="path">An absolute path.</param>
        /// <returns>The city with the longest such directory.</returns>
        private static AbstractSEECity CityContaining(string path)
        {
            string normalized = path.Replace('\\', '/').TrimEnd('/') + "/";
            return UnityEngine.Object.FindObjectsByType<AbstractSEECity>(UnityEngine.FindObjectsSortMode.None)
                              .Select(c => (city: c, directory: SourceLocator.SourceDirectoryOf(c)))
                              .Where(c => c.directory != null)
                              .Select(c => (c.city, directory: c.directory.Replace('\\', '/').TrimEnd('/') + "/"))
                              .Where(c => normalized.StartsWith(c.directory, System.StringComparison.OrdinalIgnoreCase))
                              .OrderByDescending(c => c.directory.Length)
                              .Select(c => c.city)
                              .FirstOrDefault();
        }

        /// <summary>
        /// Sets logpoints for probe_run in the running debug session (replacing earlier ones):
        /// each logs its message, with {expressions} evaluated by the debug adapter, instead of
        /// stopping. Used by probe_run, not offered to the agent as a tool of its own.
        /// </summary>
        /// <param name="args">"probes": objects with file, line and message; "only_session_program":
        /// if true, nothing is set unless every file lies in the project folder of the debugged program.</param>
        /// <returns>The JSON answer: per probe its absolute file, or why it was not set; "supported"
        /// is false if there is no session or the adapter cannot log.</returns>
        internal JObject SetLogpoints(JObject args)
        {
            DebugAdapterProtocolSession session = DebugAdapterProtocolManager.ActiveSession;
            if (session == null || !session.IsReady)
            {
                return Unsupported(session == null ? "No debug session runs." : "The debug session is still starting.");
            }
            if (!session.SupportsLogPoints)
            {
                return Unsupported("The debug adapter does not support logpoints.");
            }
            if (args["probes"] is not JArray probes || probes.Count == 0)
            {
                return AgentCommandServer.Error("logpoints_set needs probes: [{file, line, message}].");
            }

            List<(string path, int line, string message)> wanted = new();
            JArray results = new();
            foreach (JObject probe in probes.OfType<JObject>())
            {
                string file = (string)probe["file"];
                int line = probe["line"]?.Type == JTokenType.Integer ? (int)probe["line"] : 0;
                string message = (string)probe["message"];
                JObject result = new() { ["file"] = file, ["line"] = line };
                results.Add(result);
                if (string.IsNullOrWhiteSpace(file) || line < 1 || string.IsNullOrEmpty(message))
                {
                    result["ok"] = false;
                    result["message"] = "Needs file, line (at least 1) and message.";
                }
                else if (!TryAbsolutePath(file, line, out string path, out string problem)
                         || !TryCheckLine(path.Replace('\\', Path.DirectorySeparatorChar), line, out problem))
                {
                    result["ok"] = false;
                    result["message"] = problem;
                }
                else
                {
                    result["ok"] = true;
                    result["path"] = path;
                    wanted.Add((path, line, message));
                }
            }
            if (results.Count != probes.Count)
            {
                return AgentCommandServer.Error("Each probe must be an object with file, line and message.");
            }
            if (wanted.Count == probes.Count && ((bool?)args["only_session_program"] ?? false))
            {
                // probe_run's default mode: logpoints only for the program being debugged.
                string directory = SessionProjectDirectory(session, out string why);
                string outside = directory == null ? null
                    : wanted.Select(w => w.path).FirstOrDefault(p => !IsInside(p, directory));
                if (directory == null || outside != null)
                {
                    return new()
                    {
                        ["ok"] = false,
                        ["supported"] = true,
                        ["in_session_program"] = false,
                        ["message"] = directory == null
                            ? $"It is unknown which files belong to the debugged program: {why}"
                            : $"{outside} is not part of the debugged program (its project folder is {directory}).",
                        ["probes"] = results
                    };
                }
            }
            if (wanted.Count < probes.Count)
            {
                // All or nothing: probe_run then falls back to inserted log statements.
                return new()
                {
                    ["ok"] = false,
                    ["supported"] = true,
                    ["message"] = "Not every probe could be set as a logpoint.",
                    ["probes"] = results
                };
            }
            List<(string path, int line)> skipped = session.SetLogpoints(wanted);
            foreach (JObject result in results.OfType<JObject>())
            {
                if (skipped.Contains(((string)result["path"], (int)result["line"])))
                {
                    result["ok"] = false;
                    result["message"] = "The user has a breakpoint on this line; it stops there instead of logging.";
                }
            }
            return new()
            {
                ["ok"] = true,
                ["supported"] = true,
                ["message"] = $"{wanted.Count - skipped.Count} logpoint(s) set.",
                ["probes"] = results,
                ["running"] = session.IsDebuggeeRunning,
                ["request_pending"] = session.ExecutionPending
            };

            static JObject Unsupported(string why) => new() { ["ok"] = false, ["supported"] = false, ["message"] = why };
        }

        /// <summary>
        /// The project folder of the debugged program: the source code directory of the session's
        /// city. For netcoredbg, the launched program (or its working directory) must lie in it too,
        /// since the city may just be the default one and unrelated to the program.
        /// </summary>
        /// <param name="session">The active session.</param>
        /// <param name="why">Why the folder is unknown, or null.</param>
        /// <returns>The folder, or null if unknown.</returns>
        private static string SessionProjectDirectory(DebugAdapterProtocolSession session, out string why)
        {
            string directory = SourceLocator.SourceDirectoryOf(session.City);
            if (directory == null)
            {
                why = "the debug session's city has no source code directory.";
                return null;
            }
            if (session.Adapter is NetCoreDebugAdapter netCore)
            {
                (string program, string cwd) = netCore.LaunchTarget;
                if (!IsInside(program, directory) && !IsInside(cwd, directory))
                {
                    why = $"the debugged program {program} does not lie in {directory}, the source folder "
                          + $"of the debug session's city '{session.City.name}'.";
                    return null;
                }
            }
            why = null;
            return directory;
        }

        /// <summary>Whether <paramref name="path"/> is <paramref name="directory"/> or lies within it.</summary>
        /// <param name="path">An absolute path, or null.</param>
        /// <param name="directory">An absolute directory.</param>
        /// <returns>Whether it lies inside; false for null or invalid paths.</returns>
        private static bool IsInside(string path, string directory)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
            {
                return false;
            }
            try
            {
                string Normalize(string p) => Path.GetFullPath(p).Replace('\\', '/').TrimEnd('/') + "/";
                return Normalize(path).StartsWith(Normalize(directory), System.StringComparison.OrdinalIgnoreCase);
            }
            catch (System.Exception e) when (e is System.ArgumentException or System.NotSupportedException or PathTooLongException)
            {
                return false;
            }
        }

        /// <summary>
        /// The logpoint lines written since the last call, and the state of the debuggee, so that
        /// probe_run knows when to stop waiting.
        /// </summary>
        /// <returns>The JSON answer with lines, dropped, ended, running and request_pending.</returns>
        internal JObject PollLogpoints()
        {
            DebugAdapterProtocolSession session = DebugAdapterProtocolManager.ActiveSession;
            if (session == null)
            {
                return new() { ["ok"] = true, ["ended"] = true, ["lines"] = new JArray(), ["dropped"] = 0 };
            }
            List<string> lines = session.TakeLogpointLines(out int dropped);
            return new()
            {
                ["ok"] = true,
                ["ended"] = false,
                ["lines"] = new JArray(lines),
                ["dropped"] = dropped,
                ["running"] = session.IsDebuggeeRunning,
                ["request_pending"] = session.ExecutionPending,
                ["stop_reason"] = session.IsDebuggeeRunning ? null : session.LastStopReason
            };
        }

        /// <summary>Removes the logpoints of probe_run.</summary>
        /// <returns>The JSON answer.</returns>
        internal JObject ClearLogpoints()
        {
            DebugAdapterProtocolSession session = DebugAdapterProtocolManager.ActiveSession;
            if (session != null && session.HasLogpoints)
            {
                session.ClearLogpoints();
                return new() { ["ok"] = true, ["message"] = "Logpoints removed." };
            }
            return new() { ["ok"] = true, ["message"] = "No logpoints were set." };
        }

        /// <summary>Lets the paused debuggee continue; returns immediately.</summary>
        /// <returns>The JSON answer.</returns>
        internal JObject Continue()
        {
            if (!TryGetPausedSession(out DebugAdapterProtocolSession session, out JObject error))
            {
                return error;
            }
            session.Continue();
            // The request is sent during the next frames; if it cannot be sent then,
            // debug_status reports it as last_request_error.
            return new()
            {
                ["ok"] = true,
                ["message"] = "Continue requested; the debuggee runs until the next breakpoint. "
                              + "Call debug_status to see where it stopped (or why the request failed)."
            };
        }

        /// <summary>Executes one step of the paused debuggee; returns immediately.</summary>
        /// <param name="kind">"over" (default), "in" or "out".</param>
        /// <returns>The JSON answer.</returns>
        internal JObject Step(string kind)
        {
            kind = string.IsNullOrWhiteSpace(kind) ? "over" : kind.Trim().ToLowerInvariant();
            if (kind is not ("over" or "in" or "out"))
            {
                return AgentCommandServer.Error($"Unknown step kind '{kind}'; use over, in or out.");
            }
            if (!TryGetPausedSession(out DebugAdapterProtocolSession session, out JObject error))
            {
                return error;
            }
            switch (kind)
            {
                case "in":
                    session.StepIn();
                    break;
                case "out":
                    session.StepOut();
                    break;
                default:
                    session.StepOver();
                    break;
            }
            return new()
            {
                ["ok"] = true,
                ["message"] = $"Step {kind} requested. Call debug_status to see where the debuggee stopped "
                              + "(or why the request failed)."
            };
        }

        /// <summary>The stack frames of the last stop, innermost first, with their nodes.</summary>
        /// <param name="limit">Maximum number of frames.</param>
        /// <returns>The JSON answer with a "frames" array.</returns>
        internal JObject Stack(int limit)
        {
            if (!TryGetFetchedState(out DebugAdapterProtocolSession session, out JObject error))
            {
                return error;
            }
            IReadOnlyList<StackFrame> frames = session.StackFrames;
            JArray described = new(frames.Take(System.Math.Max(1, limit)).Select(DescribeFrame));
            return new()
            {
                ["ok"] = true,
                ["message"] = $"{frames.Count} stack frame(s), showing {described.Count}.",
                ["frames"] = described
            };
        }

        /// <summary>The variables of one stack frame at the last stop, by scope.</summary>
        /// <param name="frameIndex">The frame (0 = innermost, see <see cref="Stack"/>).</param>
        /// <param name="limit">Maximum number of variables per scope.</param>
        /// <returns>The JSON answer with a "scopes" array.</returns>
        internal JObject Variables(int frameIndex, int limit)
        {
            if (!TryGetFetchedState(out DebugAdapterProtocolSession session, out JObject error))
            {
                return error;
            }
            if (frameIndex < 0 || frameIndex >= session.StackFrames.Count)
            {
                return AgentCommandServer.Error($"There is no frame {frameIndex}; "
                                                + $"the stack has {session.StackFrames.Count} frame(s).");
            }
            JArray scopes = new();
            foreach ((Scope scope, List<Variable> variables) in session.VariablesOfFrame(frameIndex))
            {
                scopes.Add(new JObject
                {
                    ["scope"] = scope.Name,
                    ["variables"] = new JArray(variables.Take(System.Math.Max(1, limit)).Select(v => new JObject
                    {
                        ["name"] = v.Name,
                        ["value"] = Shorten(v.Value),
                        ["type"] = v.Type
                    })),
                    ["count"] = variables.Count
                });
            }
            StackFrame frame = session.StackFrames[frameIndex];
            return new()
            {
                ["ok"] = true,
                ["message"] = $"Variables of {frame.Name} (frame {frameIndex}) at the last stop.",
                ["scopes"] = scopes
            };
        }

        /// <summary>
        /// A stack frame with its source location and the node declared there.
        /// </summary>
        /// <param name="frame">The frame.</param>
        /// <param name="index">Its index (0 = innermost).</param>
        /// <returns>JSON with index, function, file, line, and node and focus_id if found.</returns>
        private JObject DescribeFrame(StackFrame frame, int index)
        {
            JObject result = new()
            {
                ["index"] = index,
                ["function"] = frame.Name,
                ["file"] = frame.Source?.Path,
                ["line"] = frame.Line
            };
            if (frame.Source?.Path != null
                && sourceLocator.TryLocate(frame.Source.Path, frame.Line, null, out Node node, out _, out _, out _))
            {
                result["node"] = AgentCommandServer.Describe(node);
                result["focus_id"] = SourceLocator.DrawnNodeOrAncestor(node)?.ID;
            }
            return result;
        }

        /// <summary>
        /// The absolute path of <paramref name="file"/> in the form the code window uses for
        /// breakpoints (see <c>DesktopCodeWindow</c>), so both show the same breakpoints.
        /// </summary>
        /// <param name="file">An absolute path, or a path a node of a city is declared in.</param>
        /// <param name="line">The line; used to find a node declared in a relative file.</param>
        /// <param name="path">The absolute path, or null.</param>
        /// <param name="problem">Why no path was found, or null.</param>
        /// <returns>Whether a path was found.</returns>
        private bool TryAbsolutePath(string file, int line, out string path, out string problem)
        {
            path = null;
            problem = null;
            string absolute = file;
            if (!Path.IsPathRooted(file))
            {
                if (!sourceLocator.TryLocate(file, line, null, out Node node, out _, out _, out problem)
                    && !sourceLocator.TryLocate(file, int.MaxValue, null, out node, out _, out _, out problem))
                {
                    problem = $"'{file}' is not an absolute path, and no city knows it: {problem}";
                    return false;
                }
                absolute = node.AbsolutePlatformPath();
            }
            path = Path.GetFullPath(absolute).Replace('/', '\\');
            return true;
        }

        /// <summary>Whether <paramref name="path"/> is a file with at least <paramref name="line"/> lines.</summary>
        /// <param name="path">The absolute path.</param>
        /// <param name="line">The line (1-based).</param>
        /// <param name="problem">Why the line cannot take a breakpoint, or null.</param>
        /// <returns>Whether the line exists.</returns>
        private static bool TryCheckLine(string path, int line, out string problem)
        {
            problem = null;
            int lines;
            try
            {
                lines = File.ReadLines(path).Count();
            }
            catch (System.Exception e) when (e is IOException or System.UnauthorizedAccessException
                                                 or System.ArgumentException or System.NotSupportedException)
            {
                problem = $"Cannot read '{path}': {e.Message}";
                return false;
            }
            if (line > lines)
            {
                problem = $"Line {line} is outside '{path}', which has {lines} line(s).";
                return false;
            }
            return true;
        }

        /// <summary>The active session if it is ready and the debuggee is paused.</summary>
        /// <param name="session">The session, or null.</param>
        /// <param name="error">The JSON failure, or null.</param>
        /// <returns>Whether such a session exists.</returns>
        private static bool TryGetPausedSession(out DebugAdapterProtocolSession session, out JObject error)
        {
            session = DebugAdapterProtocolManager.ActiveSession;
            error = session == null
                ? AgentCommandServer.Error("No debug session. Ask the user to start one with the Run button of SEE's debugger.")
                : !session.IsReady || !session.Launched
                    ? AgentCommandServer.Error(session.LaunchError != null
                                                   ? $"The debug adapter could not launch the program: {session.LaunchError}"
                                                   : "The debug session is still starting.")
                    : session.ExecutionPending
                        ? AgentCommandServer.Error("A continue or step request is still being processed; "
                                                   + "call debug_status until the debuggee has stopped again.")
                        : session.IsDebuggeeRunning
                            ? AgentCommandServer.Error("The debuggee is running; it must be stopped at a breakpoint first.")
                            : null;
            return error == null;
        }

        /// <summary>The active session if the state of its last stop has been fetched.</summary>
        /// <param name="session">The session, or null.</param>
        /// <param name="error">The JSON failure, or null.</param>
        /// <returns>Whether such a session exists.</returns>
        private static bool TryGetFetchedState(out DebugAdapterProtocolSession session, out JObject error)
        {
            if (!TryGetPausedSession(out session, out error))
            {
                return false;
            }
            if (!session.StateFetched)
            {
                error = AgentCommandServer.Error(session.FetchError != null
                                                     ? $"The state of the stop is unknown: {session.FetchError}"
                                                     : "The debuggee has stopped; its state is still being fetched. Ask again.");
                return false;
            }
            return true;
        }

        /// <summary><paramref name="value"/> cut to <see cref="maxValueLength"/> characters.</summary>
        /// <param name="value">The value, or null.</param>
        /// <returns>The shortened value.</returns>
        private static string Shorten(string value) =>
            value == null || value.Length <= maxValueLength ? value : value.Substring(0, maxValueLength) + "…";
    }
}
#endif
