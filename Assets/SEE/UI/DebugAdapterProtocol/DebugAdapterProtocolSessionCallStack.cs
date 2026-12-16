using Michsky.MUIP;
using SEE.Controls.Players;
using SEE.Extensions;
using SEE.Graphs;
using SEE.UI.Window;
using SEE.UI.Window.CallStackWindow;
using SEE.UI.Window.CodeWindow;
using SEE.Utils;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using StackFrame = Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages.StackFrame;

namespace SEE.UI.DebugAdapterProtocol
{
    /// <summary>
    /// This part of the <see cref="DebugAdapterProtocolSession"/> class shows the call stack
    /// of the paused debuggee in a <see cref="CallStackWindow"/>.
    /// </summary>
    public partial class DebugAdapterProtocolSession
    {
        /// <summary>
        /// Name of the button in the debug controls that opens the call stack window.
        /// </summary>
        private const string callStackButtonName = "CallStack";

        /// <summary>
        /// Name of the existing button the call stack button is copied from.
        /// </summary>
        private const string callStackButtonTemplateName = "Variables";

        /// <summary>
        /// Icon of the call stack button (Font Awesome "list-ol").
        /// </summary>
        private const string callStackButtonIcon = "\uF0CB";

        /// <summary>
        /// The call stack window. Null until it is opened the first time.
        /// </summary>
        private CallStackWindow callStackWindow;

        /// <summary>
        /// The code window showing the frame last selected in the call stack window.
        /// It is tracked apart from <see cref="lastCodeWindow"/>, which always shows the
        /// stop position, so that both marks are cleared when the debuggee continues.
        /// </summary>
        private CodeWindow selectedFrameCodeWindow;

        /// <summary>
        /// Adds the call stack button to the debug controls, right after the variables button.
        /// The button is a copy of the variables button with another icon, so the
        /// controls prefab needs no change. Must be executed on the main thread.
        /// </summary>
        private void AddCallStackButton()
        {
            Transform template = controls.transform.Find(callStackButtonTemplateName);
            if (template == null || controls.transform.Find(callStackButtonName) != null)
            {
                return;
            }
            GameObject button = Instantiate(template.gameObject, template.parent, false);
            button.name = callStackButtonName;
            button.transform.SetSiblingIndex(template.GetSiblingIndex() + 1);
            button.MustGetComponent<ButtonManager>().SetText(callStackButtonIcon);
        }

        /// <summary>
        /// Opens the call stack window, or brings it to the front if it is already open.
        /// </summary>
        private void OpenCallStack()
        {
            WindowSpace manager = WindowSpaceManager.WindowSpaceOfLocalPlayer;
            if (callStackWindow == null)
            {
                callStackWindow = FindOpenCallStackWindow();
                if (callStackWindow == null)
                {
                    callStackWindow = Canvas.AddComponent<CallStackWindow>();
                    manager.AddWindow(callStackWindow);
                }
                AttachCallStackWindow();
            }
            manager.ActiveWindow = callStackWindow;
        }

        /// <summary>
        /// Returns the call stack window that is already open in the window space of the
        /// local player (for example, one left over from a previous session), or null.
        /// </summary>
        /// <returns>The open call stack window or null.</returns>
        private static CallStackWindow FindOpenCallStackWindow()
        {
            return WindowSpaceManager.WindowSpaceOfLocalPlayer.Windows.OfType<CallStackWindow>().FirstOrDefault();
        }

        /// <summary>
        /// Connects <see cref="callStackWindow"/> to this session and shows the current frames.
        /// </summary>
        private void AttachCallStackWindow()
        {
            callStackWindow.OnFrameSelected = ShowStackFrame;
            callStackWindow.StackFrames = IsRunning ? new List<StackFrame>() : stackFrames;
        }

        /// <summary>
        /// Shows the current <see cref="stackFrames"/> in the call stack window, if it is open.
        /// Must be executed on the main thread.
        /// </summary>
        private void UpdateCallStackWindow()
        {
            if (callStackWindow == null)
            {
                // A window opened during a previous session is reused.
                callStackWindow = FindOpenCallStackWindow();
            }
            if (callStackWindow != null)
            {
                AttachCallStackWindow();
            }
        }

        /// <summary>
        /// Shows the code of <paramref name="frame"/> in a code window and highlights its node
        /// in the city. Called when the user selects a frame in the call stack window.
        /// </summary>
        /// <param name="frame">The selected stack frame.</param>
        private void ShowStackFrame(StackFrame frame)
        {
            if (IsRunning || !CallStackWindow.HasSource(frame))
            {
                return;
            }
            ClearSelectedFrameMark();
            TryGetNodeAt(frame.Source.Path, frame.Line, out Node node);
            selectedFrameCodeWindow = ShowCode(frame.Source.Path, frame.Line, node, makeActive: true, scroll: true, highlightDuration: highlightDurationInitial);
        }

        /// <summary>
        /// Clears the mark of the frame last selected in the call stack window, if any.
        /// A code window marks only one line. Hence, if the frame is in the code window of the
        /// stop position, its mark has replaced the one of the stop position, which is restored.
        /// </summary>
        private void ClearSelectedFrameMark()
        {
            if (selectedFrameCodeWindow)
            {
                selectedFrameCodeWindow.MarkLine(selectedFrameCodeWindow == lastCodeWindow ? lastCodeLine : 0);
            }
            selectedFrameCodeWindow = null;
        }

        /// <summary>
        /// Empties the call stack window and detaches it from this session, which is ending.
        /// </summary>
        private void ClearCallStackWindow()
        {
            if (callStackWindow != null)
            {
                callStackWindow.OnFrameSelected = null;
                callStackWindow.StackFrames = new List<StackFrame>();
            }
        }
    }
}
