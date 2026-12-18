using SEE.Graphs;
using SEE.Extensions;
using SEE.UI.Window;
using SEE.UI.Window.CodeWindow;
using SEE.Utils;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using StackFrame = Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages.StackFrame;
using SEE.Controls.Players;
using SEE.Graphs.Utils;

namespace SEE.UI.DebugAdapterProtocol
{
    /// <summary>
    /// This part of the <see cref="DebugAdapterProtocolSession"/> class handles updating the code position in the UI.
    /// </summary>
    public partial class DebugAdapterProtocolSession
    {
        /// <summary>
        /// Updates the code position.
        /// Marks it in the code window and highlights it in the city.
        /// Must be executed on the main thread.
        /// </summary>
        private void UpdateCodePosition()
        {
            if (IsRunning)
            {
                return;
            }

            StackFrame stackFrameWithSource = stackFrames.FirstOrDefault(frame => frame.Source != null);
            if (stackFrameWithSource == null)
            {
                return;
            }

            lastCodePath = stackFrameWithSource.Source.Path;
            lastCodeLine = stackFrameWithSource.Line;

            if (sourceRangeIndex != null)
            {
                string sourceRangeIndexPath = lastCodePath.Replace("\\", "/");
                if (sourceRangeIndexPath.StartsWith(City.SourceCodeDirectory.AbsolutePath))
                {
                    sourceRangeIndexPath = sourceRangeIndexPath.Substring(City.SourceCodeDirectory.AbsolutePath.Length);
                    if (sourceRangeIndexPath.StartsWith("/"))
                    {
                        sourceRangeIndexPath = sourceRangeIndexPath.Substring(1);
                    }
                }
                Node node;
                if (sourceRangeIndex.TryGetValue(sourceRangeIndexPath, lastCodeLine, out node))
                {
                    if (lastHighlighted != null && lastHighlighted.ID != node.ID)
                    {
                        Edge edge = lastHighlighted.Outgoings.FirstOrDefault(e => e.Target.ID == node.ID);
                        if (edge)
                        {
                            edge.Operator().Highlight(highlightDurationInitial, false);
                        }
                    }
                    float duration = lastHighlighted == null || lastHighlighted.ID != node.ID ? highlightDurationInitial : highlightDurationRepeated;
                    lastHighlighted = node;
                    ShowCodePosition(true, true, highlightDurationInitial);
                }
                else
                {
                    ShowCodePosition(true, true, -1);
                }
            }
            else
            {
                ShowCodePosition(true, true, -1);
            }
        }

        /// <summary>
        /// Shows the code position.
        /// </summary>
        /// <param name="makeActive">Whether to make the code window active.</param>
        /// <param name="scroll">Whether to scroll the code window.</param>
        /// <param name="highlightDuration">The highlight duration (seconds) in the city.</param>
        private void ShowCodePosition(bool makeActive = false, bool scroll = false, float highlightDuration = highlightDurationInitial)
        {
            WindowSpace manager = WindowSpaceManager.WindowSpaceOfLocalPlayer;
            CodeWindow codeWindow = manager.Windows.OfType<CodeWindow>().FirstOrDefault(window => Filenames.OnCurrentPlatform(window.FilePath) == Filenames.OnCurrentPlatform(lastCodePath));
            if (codeWindow == null)
            {
                codeWindow = Canvas.AddComponent<CodeWindow>();
                codeWindow.Title = Path.GetFileName(lastCodePath);
                // Until its file is loaded, the window holds a one-line placeholder, and a line marked
                // in it is lost when the text arrives. So the line is marked only once the window has
                // started and its file has been loaded, whichever comes last.
                StartedAndLoadedGate gate = new(MarkWhenLoaded, () => codeWindow != null);
                loadingCodeWindow = codeWindow;
                loadingCodeWindowGate = gate;
                LoadCodeWindowAsync(codeWindow, lastCodePath, gate).Forget();
                manager.AddWindow(codeWindow);
                codeWindow.OnComponentInitialized += gate.Started;
                codeWindow.OnComponentInitialized += MakeActive;
            }
            else if (codeWindow == loadingCodeWindow && loadingCodeWindowGate is { IsPending: true })
            {
                // Still loading: the latest code position is marked once the text is there.
                MakeActive();
            }
            else
            {
                Mark();
                MakeActive();
            }
            if (lastHighlighted && highlightDuration > 0)
            {
                lastHighlighted.Operator().Highlight(highlightDuration, false);
            }

            lastCodeWindow = codeWindow;


            void MakeActive()
            {
                if (makeActive)
                {
                    manager.ActiveWindow = codeWindow;
                }
            }
            void Mark()
            {
                if (scroll)
                {
                    codeWindow.ScrolledVisibleLine = lastCodeLine;
                }
                else
                {
                    codeWindow.MarkLine(lastCodeLine);
                }
            }
            void MarkWhenLoaded()
            {
                // Meanwhile, the debuggee may have continued or stopped in another file.
                if (!IsRunning && Filenames.OnCurrentPlatform(codeWindow.FilePath) == Filenames.OnCurrentPlatform(lastCodePath))
                {
                    Mark();
                }
            }
        }

        /// <summary>
        /// The code window most recently opened by <see cref="ShowCodePosition"/>, whose line is
        /// marked by <see cref="loadingCodeWindowGate"/>.
        /// </summary>
        private CodeWindow loadingCodeWindow;

        /// <summary>
        /// Marks the code position in <see cref="loadingCodeWindow"/> once it has started and its
        /// file has been loaded.
        /// </summary>
        private StartedAndLoadedGate loadingCodeWindowGate;

        /// <summary>
        /// Loads <paramref name="path"/> into <paramref name="codeWindow"/> and then tells
        /// <paramref name="gate"/> that the file has been loaded.
        /// </summary>
        /// <param name="codeWindow">The new code window.</param>
        /// <param name="path">The file to show.</param>
        /// <param name="gate">The gate that marks the code position.</param>
        private static async UniTaskVoid LoadCodeWindowAsync(CodeWindow codeWindow, string path, StartedAndLoadedGate gate)
        {
            await codeWindow.EnterFromFileAsync(path);
            // A window whose file cannot be read destroys itself, which takes effect at the end of
            // the frame; after it, the gate sees that the window is gone.
            await UniTask.NextFrame();
            gate.Loaded();
        }

        /// <summary>
        /// Clears the last code position.
        /// </summary>
        private void ClearLastCodePosition()
        {
            if (lastCodeWindow)
            {
                lastCodeWindow.MarkLine(0);
            }
        }
    }
}
