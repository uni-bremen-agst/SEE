using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using System;
using System.Collections.Generic;
using System.Linq;
using SEE.UI.Window.ConsoleWindow;
using Debug = UnityEngine.Debug;
using StackFrame = Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages.StackFrame;

namespace SEE.UI.DebugAdapterProtocol
{
    /// <summary>
    /// This part of the <see cref="DebugAdapterProtocolSession"/> class lets code outside the UI
    /// (the debugger tools of the AI agent in <c>SEE.Tools.AI</c>) observe and control the session.
    ///
    /// <para>
    /// All members must be used on the main thread. The control methods only queue the
    /// request, exactly like the buttons of the debug controls; they return immediately.
    /// </para>
    /// </summary>
    public partial class DebugAdapterProtocolSession
    {
        /// <summary>
        /// Whether <see cref="StackFrames"/> and <see cref="VariablesOfFrame"/> show the state of
        /// the last stop. False while the debuggee runs and while that state is still being fetched.
        /// </summary>
        private volatile bool stateFetched;

        /// <summary>The reason of the last stop (e.g. "Breakpoint", "Step"), or null.</summary>
        private volatile string lastStopReason;

        /// <summary>See <see cref="Launched"/>.</summary>
        private volatile bool launched;

        /// <summary>See <see cref="LaunchError"/>.</summary>
        private volatile string launchError;

        /// <summary>
        /// Whether the debug adapter has launched the program (answered the launch request or
        /// reported a stop). Before that, no stop and no running state are known.
        /// </summary>
        internal bool Launched => launched;

        /// <summary>Why the debug adapter refused to launch the program, or null.</summary>
        internal string LaunchError => launchError;

        /// <summary>
        /// Records the answer to the launch (or restart) request.
        /// </summary>
        /// <param name="error">The reason it failed, or null if the program was launched.</param>
        private void OnLaunchAnswered(string error)
        {
            if (error == null)
            {
                launchError = null;
                launched = true;
                IsRunning = true;
            }
            else
            {
                launchError = error;
                ConsoleWindow.AddMessage($"The program could not be launched: {error}\n", "Adapter", "Error");
                Debug.LogWarning($"The program could not be launched: {error}");
            }
        }

        /// <summary>Whether the debug adapter is initialized and its host is running.</summary>
        internal bool IsReady => capabilities != null && adapterHost is { IsRunning: true };

        /// <summary>Whether the debuggee is currently running (not paused).</summary>
        internal bool IsDebuggeeRunning => IsRunning;

        /// <summary>
        /// Whether the stack frames and variables of the last stop have been fetched; see
        /// <see cref="stateFetched"/>.
        /// </summary>
        internal bool StateFetched => stateFetched && !IsRunning && !executionPending;

        /// <summary>The reason of the last stop (e.g. "Breakpoint", "Step"), or null.</summary>
        internal string LastStopReason => lastStopReason;

        /// <summary>
        /// Why the state of the last stop could not be fetched, or null. While it is set,
        /// <see cref="StateFetched"/> is false.
        /// </summary>
        internal string FetchError => fetchError;

        /// <summary>The id of the thread SEE shows and controls (see <c>MainThread</c>), or null.</summary>
        internal int? ThreadId => MainThread?.Id;

        /// <summary>
        /// The stack frames of the thread of the last stop (see <see cref="ThreadId"/>), innermost first.
        /// Only meaningful if <see cref="StateFetched"/>.
        /// </summary>
        internal IReadOnlyList<StackFrame> StackFrames => stackFrames;

        /// <summary>
        /// The variables of the stack frame with the given index (0 = innermost) of the thread
        /// of the last stop, by scope, as fetched at the last stop. Nested variables are not included.
        /// </summary>
        /// <param name="frameIndex">Index into <see cref="StackFrames"/>.</param>
        /// <returns>The variables by scope; empty if the frame or its variables are unknown.</returns>
        internal IReadOnlyDictionary<Scope, List<Variable>> VariablesOfFrame(int frameIndex)
        {
            if (frameIndex < 0 || frameIndex >= stackFrames.Count || MainThread == null
                || !variables.TryGetValue(MainThread, out Dictionary<StackFrame, Dictionary<Scope, List<Variable>>> frames)
                || !frames.TryGetValue(stackFrames[frameIndex], out Dictionary<Scope, List<Variable>> scopes))
            {
                return new Dictionary<Scope, List<Variable>>();
            }
            return scopes;
        }

        /// <summary>
        /// Queues a continue request, like the Continue button, and marks it as pending
        /// (see <see cref="ExecutionPending"/>).
        /// </summary>
        internal void Continue() =>
            RequestExecution(thread => adapterHost.SendRequest(new ContinueRequest { ThreadId = thread },
                                                               _ => OnExecutionAccepted(), (_, e) => OnExecutionFailed(e)));

        /// <summary>Like <see cref="Continue"/>, for a step over (the Step Over button).</summary>
        internal void StepOver() =>
            RequestExecution(thread => adapterHost.SendRequest(new NextRequest { ThreadId = thread, Granularity = steppingGranularity },
                                                               _ => OnExecutionAccepted(), (_, e) => OnExecutionFailed(e)));

        /// <summary>Like <see cref="Continue"/>, for a step in (the Step In button).</summary>
        internal void StepIn() =>
            RequestExecution(thread => adapterHost.SendRequest(new StepInRequest { ThreadId = thread, Granularity = steppingGranularity },
                                                               _ => OnExecutionAccepted(), (_, e) => OnExecutionFailed(e)));

        /// <summary>Like <see cref="Continue"/>, for a step out (the Step Out button).</summary>
        internal void StepOut() =>
            RequestExecution(thread => adapterHost.SendRequest(new StepOutRequest { ThreadId = thread, Granularity = steppingGranularity },
                                                               _ => OnExecutionAccepted(), (_, e) => OnExecutionFailed(e)));

        /// <summary>
        /// Whether a continue or step request queued by <see cref="Continue"/>, <see cref="StepOver"/>,
        /// <see cref="StepIn"/> or <see cref="StepOut"/> has not had an outcome yet: it is queued, or
        /// the debug adapter has neither answered it nor reported a stop. While it is pending, the
        /// state of the previous stop is outdated (see <see cref="StateFetched"/>).
        /// </summary>
        internal bool ExecutionPending => executionPending;

        /// <summary>Why the last continue or step request failed, or null if it did not.</summary>
        internal string LastExecutionError => lastExecutionError;

        /// <summary>See <see cref="ExecutionPending"/>.</summary>
        private volatile bool executionPending;

        /// <summary>See <see cref="LastExecutionError"/>.</summary>
        private volatile string lastExecutionError;

        /// <summary>
        /// Marks an execution request as pending, which hides the state of the previous stop at
        /// once, and queues <paramref name="send"/>, which must send the request for the given
        /// thread id with <see cref="OnExecutionAccepted"/> and <see cref="OnExecutionFailed"/>
        /// as callbacks.
        /// </summary>
        /// <param name="send">Sends the request.</param>
        private void RequestExecution(Action<int> send)
        {
            lastExecutionError = null;
            executionPending = true;
            actions.Enqueue(() =>
            {
                if (IsRunning || MainThread == null)
                {
                    // Nothing to continue: the request is not sent, and debug_status says so.
                    lastExecutionError = IsRunning
                        ? "The request was not sent: the debuggee was already running."
                        : "The request was not sent: the debug adapter reports no thread.";
                    executionPending = false;
                    ConsoleWindow.AddMessage(lastExecutionError + "\n", "Adapter", "Warning");
                    return;
                }
                try
                {
                    send(MainThread.Id);
                }
                catch (Exception e)
                {
                    // E.g. the adapter host has stopped; without this the request would stay pending.
                    OnExecutionFailed(e);
                }
            });
        }

        /// <summary>
        /// Called (on the thread of the debug adapter host) when the debug adapter has accepted
        /// a pending execution request: the debuggee runs now. Debug adapters need not send a
        /// continued event for a request, so <see cref="IsRunning"/> is set here. If the stop
        /// has been reported already, nothing is left to do.
        /// </summary>
        private void OnExecutionAccepted()
        {
            if (executionPending)
            {
                IsRunning = true;
                executionPending = false;
            }
        }

        /// <summary>
        /// Called (on the thread of the debug adapter host) when the debug adapter has rejected
        /// a pending execution request; the debuggee stays at the previous stop.
        /// </summary>
        /// <param name="error">The reason.</param>
        private void OnExecutionFailed(Exception error)
        {
            lastExecutionError = error.Message;
            executionPending = false;
        }

        /// <summary>
        /// Records that the state of a new stop is being fetched; called when
        /// <see cref="IsRunning"/> changes.
        /// </summary>
        /// <param name="running">The new value of <see cref="IsRunning"/>.</param>
        private void OnRunningChanged(bool running)
        {
            stateFetched = false;
            if (!running)
            {
                // Runs after the actions that fetch threads, stack frames and variables. If one of
                // them failed, the state is not current, and debug_status says why.
                actions.Enqueue(() => stateFetched = !IsRunning && fetchError == null);
            }
        }

        /// <summary>
        /// Records the reason of a stop. Called before <see cref="IsRunning"/> is set to false.
        /// </summary>
        /// <param name="stoppedEvent">The stopped event.</param>
        private void RecordStop(StoppedEvent stoppedEvent)
        {
            launched = true;
            lastStopReason = stoppedEvent.Reason.ToString();
            // The thread that stopped, which need not be the first one (#1083).
            stoppedThreadId = stoppedEvent.ThreadId ?? noThread;
            if (executionPending)
            {
                // The stop is reported before the answer to the request. Without a continued
                // event IsRunning is still false, so setting it to false would not fetch the
                // state of the new stop; it is set to true first.
                IsRunning = true;
                executionPending = false;
            }
        }

        /// <summary>Clears a pending execution request when the debuggee has ended.</summary>
        private void ClearExecutionPending()
        {
            executionPending = false;
        }

        #region Logpoints

        /// <summary>
        /// Starts every line a logpoint of the AI agent's probe_run writes (the same marker as its
        /// inserted log statements); such output is collected for the agent, not shown in the console.
        /// </summary>
        internal const string ProbeMarker = "@@SEE-PROBE@@";

        /// <summary>At most this many logpoint lines are kept until the agent fetches them.</summary>
        internal const int MaxLogpointLines = 10000;

        /// <summary>Whether the debug adapter supports logpoints (<see cref="SourceBreakpoint.LogMessage"/>).</summary>
        internal bool SupportsLogPoints => capabilities?.SupportsLogPoints == true;

        /// <summary>
        /// The logpoints of the agent by path (in the form of <see cref="DebugBreakpointManager"/>)
        /// and line. They are sent to the adapter together with the user's breakpoints, but are not
        /// shown in code windows. Main thread only.
        /// </summary>
        private readonly Dictionary<string, Dictionary<int, SourceBreakpoint>> logpoints = new();

        /// <summary>Output lines of logpoints not yet fetched by the agent (written by the adapter's thread).</summary>
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> logpointLines = new();

        /// <summary>Number of lines in <see cref="logpointLines"/>.</summary>
        private int logpointLineCount;

        /// <summary>Number of logpoint lines dropped because <see cref="MaxLogpointLines"/> were waiting.</summary>
        private int droppedLogpointLines;

        /// <summary>Whether the agent has logpoints set.</summary>
        internal bool HasLogpoints => logpoints.Count > 0;

        /// <summary>
        /// Sets the agent's logpoints, replacing earlier ones, and sends them to the debug adapter.
        /// A line with a breakpoint of the user keeps that breakpoint; its logpoint is skipped.
        /// </summary>
        /// <param name="wanted">Path (as <see cref="DebugBreakpointManager"/> stores it), line and log message.</param>
        /// <returns>The logpoints skipped because of a breakpoint of the user.</returns>
        internal List<(string path, int line)> SetLogpoints(IEnumerable<(string path, int line, string message)> wanted)
        {
            HashSet<string> changed = new(logpoints.Keys);
            logpoints.Clear();
            List<(string path, int line)> skipped = new();
            foreach ((string path, int line, string message) in wanted)
            {
                if (DebugBreakpointManager.Breakpoints.TryGetValue(path, out Dictionary<int, SourceBreakpoint> user)
                    && user.ContainsKey(line))
                {
                    skipped.Add((path, line));
                    continue;
                }
                if (!logpoints.TryGetValue(path, out Dictionary<int, SourceBreakpoint> lines))
                {
                    logpoints.Add(path, lines = new());
                }
                lines[line] = new SourceBreakpoint { Line = line, LogMessage = message };
                changed.Add(path);
            }
            // The adapter's thread may add lines meanwhile, so count each removal.
            while (logpointLines.TryDequeue(out _))
            {
                System.Threading.Interlocked.Decrement(ref logpointLineCount);
            }
            System.Threading.Interlocked.Exchange(ref droppedLogpointLines, 0);
            foreach (string path in changed)
            {
                SendBreakpoints(path);
            }
            return skipped;
        }

        /// <summary>Removes the agent's logpoints from the debug adapter.</summary>
        internal void ClearLogpoints()
        {
            List<string> paths = logpoints.Keys.ToList();
            logpoints.Clear();
            foreach (string path in paths)
            {
                SendBreakpoints(path);
            }
        }

        /// <summary>
        /// The logpoint lines written since the last call, and how many were dropped meanwhile
        /// because the agent did not fetch them in time.
        /// </summary>
        /// <param name="dropped">The number of dropped lines.</param>
        /// <returns>The lines, oldest first.</returns>
        internal List<string> TakeLogpointLines(out int dropped)
        {
            List<string> lines = new();
            while (logpointLines.TryDequeue(out string line))
            {
                lines.Add(line);
                System.Threading.Interlocked.Decrement(ref logpointLineCount);
            }
            dropped = System.Threading.Interlocked.Exchange(ref droppedLogpointLines, 0);
            return lines;
        }

        /// <summary>
        /// Takes the lines of <paramref name="output"/> that a logpoint of the agent wrote and
        /// returns the rest, which is shown in the console as usual. Called on the adapter's thread.
        /// </summary>
        /// <param name="output">The output of an output event.</param>
        /// <returns>The output without logpoint lines; null if nothing is left.</returns>
        private string CollectLogpointOutput(string output)
        {
            if (output == null || !output.Contains(ProbeMarker))
            {
                return output;
            }
            List<string> rest = new();
            foreach (string line in output.Split('\n'))
            {
                if (!line.Contains(ProbeMarker))
                {
                    rest.Add(line);
                }
                else if (System.Threading.Interlocked.Increment(ref logpointLineCount) <= MaxLogpointLines)
                {
                    logpointLines.Enqueue(line.TrimEnd('\r'));
                }
                else
                {
                    System.Threading.Interlocked.Decrement(ref logpointLineCount);
                    System.Threading.Interlocked.Increment(ref droppedLogpointLines);
                }
            }
            return rest.All(line => string.IsNullOrWhiteSpace(line)) ? null : string.Join("\n", rest);
        }

        /// <summary>
        /// Sends the breakpoints of <paramref name="path"/> to the debug adapter: the user's
        /// breakpoints and the agent's logpoints on other lines. Main thread only.
        /// </summary>
        /// <param name="path">The path, as <see cref="DebugBreakpointManager"/> stores it.</param>
        private void SendBreakpoints(string path)
        {
            actions.Enqueue(() =>
            {
                adapterHost.SendRequest(new SetBreakpointsRequest
                {
                    Source = new Source { Path = path, Name = path },
                    Breakpoints = BreakpointsToSend(path),
                }, _ => { });
            });
        }

        /// <summary>The user's breakpoints of <paramref name="path"/> plus the agent's logpoints on other lines.</summary>
        /// <param name="path">The path, as <see cref="DebugBreakpointManager"/> stores it.</param>
        /// <returns>The breakpoints to send.</returns>
        private List<SourceBreakpoint> BreakpointsToSend(string path)
        {
            List<SourceBreakpoint> result = DebugBreakpointManager.Breakpoints.TryGetValue(path, out Dictionary<int, SourceBreakpoint> user)
                ? user.Values.ToList()
                : new();
            if (logpoints.TryGetValue(path, out Dictionary<int, SourceBreakpoint> agent))
            {
                result.AddRange(agent.Values.Where(l => user == null || !user.ContainsKey(l.Line)));
            }
            return result;
        }

        #endregion

        /// <summary>The breakpoints of <see cref="DebugBreakpointManager"/> as (path, line) pairs.</summary>
        /// <returns>All breakpoints, ordered by path and line.</returns>
        internal static IEnumerable<(string path, int line)> AllBreakpoints() =>
            DebugBreakpointManager.Breakpoints
                                  .SelectMany(file => file.Value.Keys.Select(line => (file.Key, line)))
                                  .OrderBy(b => b.Key).ThenBy(b => b.line);
    }
}
