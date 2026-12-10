using SEE.Graphs;
using SEE.Extensions;
using SEE.UI.Window;
using SEE.UI.Window.CodeWindow;
using SEE.UI.Window.CallStackWindow;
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

            StackFrame stackFrameWithSource = CallStackWindow.CurrentFrame(stackFrames);
            if (stackFrameWithSource == null)
            {
                return;
            }

            lastCodePath = stackFrameWithSource.Source.Path;
            lastCodeLine = stackFrameWithSource.Line;

            if (TryGetNodeAt(lastCodePath, lastCodeLine, out Node node))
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
                ShowCodePosition(true, true, duration);
            }
            else
            {
                ShowCodePosition(true, true, -1);
            }
        }

        /// <summary>
        /// Looks up the node of the city whose source range contains <paramref name="line"/>
        /// of the file <paramref name="path"/>.
        /// </summary>
        /// <param name="path">The absolute path of the file, as the debug adapter reports it.</param>
        /// <param name="line">The line (1-based).</param>
        /// <param name="node">The node found, or null.</param>
        /// <returns>Whether a node was found.</returns>
        private bool TryGetNodeAt(string path, int line, out Node node)
        {
            node = null;
            if (sourceRangeIndex == null || path == null)
            {
                return false;
            }
            string sourceRangeIndexPath = path.Replace("\\", "/");
            if (sourceRangeIndexPath.StartsWith(City.SourceCodeDirectory.AbsolutePath))
            {
                sourceRangeIndexPath = sourceRangeIndexPath.Substring(City.SourceCodeDirectory.AbsolutePath.Length);
                if (sourceRangeIndexPath.StartsWith("/"))
                {
                    sourceRangeIndexPath = sourceRangeIndexPath.Substring(1);
                }
            }
            return sourceRangeIndex.TryGetValue(sourceRangeIndexPath, line, out node);
        }

        /// <summary>
        /// Shows the code position.
        /// </summary>
        /// <param name="makeActive">Whether to make the code window active.</param>
        /// <param name="scroll">Whether to scroll the code window.</param>
        /// <param name="highlightDuration">The highlight duration (seconds) in the city.</param>
        private void ShowCodePosition(bool makeActive = false, bool scroll = false, float highlightDuration = highlightDurationInitial)
        {
            lastCodeWindow = ShowCode(lastCodePath, lastCodeLine, lastHighlighted, makeActive, scroll, highlightDuration);
        }

        /// <summary>
        /// Shows <paramref name="line"/> of the file <paramref name="path"/> in a code window
        /// (opening one if needed) and highlights <paramref name="node"/> in the city.
        /// </summary>
        /// <param name="path">The absolute path of the file.</param>
        /// <param name="line">The line to mark (1-based).</param>
        /// <param name="node">The node to highlight; may be null.</param>
        /// <param name="makeActive">Whether to make the code window active.</param>
        /// <param name="scroll">Whether to scroll the code window.</param>
        /// <param name="highlightDuration">The highlight duration (seconds) in the city.
        /// Nothing is highlighted if it is not positive.</param>
        /// <returns>The code window showing the file.</returns>
        private CodeWindow ShowCode(string path, int line, Node node, bool makeActive, bool scroll, float highlightDuration)
        {
            WindowSpace manager = WindowSpaceManager.WindowSpaceOfLocalPlayer;
            CodeWindow codeWindow = manager.Windows.OfType<CodeWindow>().FirstOrDefault(window => Filenames.OnCurrentPlatform(window.FilePath) == Filenames.OnCurrentPlatform(path));
            if (codeWindow == null)
            {
                codeWindow = Canvas.AddComponent<CodeWindow>();
                codeWindow.Title = Path.GetFileName(path);
                codeWindow.EnterFromFileAsync(path).Forget();
                manager.AddWindow(codeWindow);
                codeWindow.OnComponentInitialized += Mark;
                codeWindow.OnComponentInitialized += MakeActive;
            }
            else
            {
                Mark();
                MakeActive();
            }
            if (node && highlightDuration > 0)
            {
                node.Operator().Highlight(highlightDuration, false);
            }

            return codeWindow;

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
                    codeWindow.ScrolledVisibleLine = line;
                }
                else
                {
                    codeWindow.MarkLine(line);
                }
            }
        }

        /// <summary>
        /// Clears the last code position and the mark of the frame selected in the
        /// call stack window, which may be in another code window.
        /// </summary>
        private void ClearLastCodePosition()
        {
            if (lastCodeWindow)
            {
                lastCodeWindow.MarkLine(0);
            }
            if (selectedFrameCodeWindow)
            {
                if (selectedFrameCodeWindow != lastCodeWindow)
                {
                    selectedFrameCodeWindow.MarkLine(0);
                }
                selectedFrameCodeWindow = null;
            }
        }
    }
}
