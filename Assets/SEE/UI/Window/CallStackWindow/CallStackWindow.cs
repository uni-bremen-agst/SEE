using Michsky.MUIP;
using Microsoft.VisualStudio.Shared.VSCodeDebugProtocol.Messages;
using SEE.Extensions;
using SEE.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace SEE.UI.Window.CallStackWindow
{
    /// <summary>
    /// A movable, scrollable window listing the stack frames of a paused debug session,
    /// innermost frame (where the debuggee stopped) first. Each row shows the function
    /// and its file and line. Clicking a row with a source file invokes
    /// <see cref="OnFrameSelected"/>, so the debug session can show that frame's code.
    /// </summary>
    public class CallStackWindow : BaseWindow
    {
        /// <summary>
        /// The prefab of the window's content. The layout (a scrollable list of items)
        /// is the same as the one of the variables window, so its prefab is reused.
        /// </summary>
        private const string callStackWindowPrefab = "Prefabs/UI/VariablesWindow/VariablesWindow";

        /// <summary>
        /// The prefab of one row. The row of the variables window is reused.
        /// </summary>
        private const string callStackWindowItemPrefab = "Prefabs/UI/VariablesWindow/VariablesWindowItem";

        /// <summary>
        /// Background color of the current frame: the innermost frame with a source,
        /// whose code position the debug session marks.
        /// </summary>
        private static readonly Color currentFrameColor = Color.magenta.Darker();

        /// <summary>
        /// Background color of the other frames with a source file.
        /// </summary>
        private static readonly Color frameColor = Color.blue.Darker();

        /// <summary>
        /// Background color of frames without a source file or line (e.g. library code).
        /// They cannot be selected.
        /// </summary>
        private static readonly Color frameWithoutSourceColor = Color.gray.Darker();

        /// <summary>
        /// The stack frames shown, innermost first.
        /// </summary>
        private IList<StackFrame> frames = new List<StackFrame>();

        /// <summary>
        /// The stack frames shown, innermost first. Setting it rebuilds the list.
        /// Null is treated like an empty list.
        /// </summary>
        public IList<StackFrame> StackFrames
        {
            get => frames;
            set
            {
                frames = value ?? new List<StackFrame>();
                if (HasStarted)
                {
                    Rebuild();
                }
            }
        }

        /// <summary>
        /// Invoked on the main thread when the user clicks a frame that has a source file.
        /// </summary>
        public Action<StackFrame> OnFrameSelected;

        /// <summary>
        /// Container for the rows of the window.
        /// </summary>
        private GameObject items;

        /// <summary>
        /// Whether <paramref name="frame"/> has a source file and a line that can be shown.
        /// </summary>
        /// <param name="frame">The stack frame.</param>
        /// <returns>Whether the frame has a source path and a positive line.</returns>
        internal static bool HasSource(StackFrame frame)
        {
            return frame?.Source != null && !string.IsNullOrEmpty(frame.Source.Path) && frame.Line > 0;
        }

        /// <summary>
        /// The frame where the debuggee is considered to be stopped: the innermost frame
        /// with a source (see <see cref="HasSource"/>). Frames without a source, such as
        /// library code, are skipped. The debug session marks this frame's code position.
        /// </summary>
        /// <param name="frames">The stack frames, innermost first; may be null.</param>
        /// <returns>The current frame, or null if no frame has a source.</returns>
        internal static StackFrame CurrentFrame(IEnumerable<StackFrame> frames)
        {
            return frames?.FirstOrDefault(HasSource);
        }

        /// <summary>
        /// The text of the row for <paramref name="frame"/>, for example <c>Main  Program.cs:12</c>.
        /// The line is left out if the frame has no valid line.
        /// </summary>
        /// <param name="frame">The stack frame.</param>
        /// <returns>The text of the row.</returns>
        internal static string Label(StackFrame frame)
        {
            if (frame == null)
            {
                return string.Empty;
            }
            string name = string.IsNullOrEmpty(frame.Name) ? "<unknown>" : frame.Name;
            if (HasSource(frame))
            {
                return $"{name}  {Path.GetFileName(frame.Source.Path)}:{frame.Line}";
            }
            // A source without a valid line still names its file, but cannot be selected.
            return string.IsNullOrEmpty(frame.Source?.Path)
                ? $"{name}  (no source)"
                : $"{name}  {Path.GetFileName(frame.Source.Path)}";
        }

        protected override void StartDesktop()
        {
            Title ??= "Call Stack";
            base.StartDesktop();

            Transform root = PrefabInstantiator.InstantiatePrefab(callStackWindowPrefab, Window.transform.Find("Content"), false).transform;
            items = root.Find("Content/Items").gameObject;
            Rebuild();
        }

        /// <summary>
        /// Replaces all rows by one row per frame in <see cref="StackFrames"/>.
        /// </summary>
        private void Rebuild()
        {
            foreach (Transform child in items.transform)
            {
                Destroyer.Destroy(child.gameObject);
            }

            StackFrame current = CurrentFrame(frames);
            foreach (StackFrame frame in frames)
            {
                AddRow(frame, isCurrent: ReferenceEquals(frame, current));
            }
        }

        /// <summary>
        /// Adds the row of <paramref name="frame"/>.
        /// </summary>
        /// <param name="frame">The stack frame.</param>
        /// <param name="isCurrent">Whether it is the innermost frame.</param>
        private void AddRow(StackFrame frame, bool isCurrent)
        {
            bool selectable = HasSource(frame);
            Color color = !selectable ? frameWithoutSourceColor : isCurrent ? currentFrameColor : frameColor;

            GameObject row = PrefabInstantiator.InstantiatePrefab(callStackWindowItemPrefab, items.transform, false);
            row.name = Label(frame);

            TextMeshProUGUI textMesh = row.transform.Find("Foreground/Text").gameObject.MustGetComponent<TextMeshProUGUI>();
            textMesh.text = Label(frame);
            textMesh.color = color.IdealTextColor();

            row.transform.Find("Background").GetComponent<UIGradient>().EffectGradient.SetKeys(
                new[] { color, color.Darker(0.3f) }.ToGradientColorKeys().ToArray(),
                new GradientAlphaKey[] { new(1, 0), new(1, 1) });

            // A frame has no children, so the expand arrow of the reused row is not needed.
            row.transform.Find("Foreground/Expand Icon").gameObject.SetActive(false);

            if (selectable && row.TryGetComponent(out PointerHelper pointerHelper))
            {
                pointerHelper.ClickEvent.AddListener(e =>
                {
                    if (e.button == PointerEventData.InputButton.Left)
                    {
                        OnFrameSelected?.Invoke(frame);
                    }
                });
            }
        }

        public override void RebuildLayout()
        {
            // Nothing needs to be done.
        }

        protected override void InitializeFromValueObject(WindowValues valueObject)
        {
            throw new NotImplementedException();
        }

        public override void UpdateFromNetworkValueObject(WindowValues valueObject)
        {
            throw new NotImplementedException();
        }

        public override WindowValues ToValueObject()
        {
            throw new NotImplementedException();
        }
    }
}
