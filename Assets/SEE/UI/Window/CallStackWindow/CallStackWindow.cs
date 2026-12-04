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
        /// Background color of the innermost frame, where the debuggee stopped.
        /// </summary>
        private static readonly Color currentFrameColor = Color.magenta.Darker();

        /// <summary>
        /// Background color of the other frames with a source file.
        /// </summary>
        private static readonly Color frameColor = Color.blue.Darker();

        /// <summary>
        /// Background color of frames without a source file (e.g. library code).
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
        /// Whether <paramref name="frame"/> has a source file that can be shown.
        /// </summary>
        /// <param name="frame">The stack frame.</param>
        /// <returns>Whether the frame has a source path.</returns>
        internal static bool HasSource(StackFrame frame)
        {
            return frame?.Source != null && !string.IsNullOrEmpty(frame.Source.Path);
        }

        /// <summary>
        /// The text of the row for <paramref name="frame"/>, for example <c>Main  Program.cs:12</c>.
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
            return HasSource(frame)
                ? $"{name}  {Path.GetFileName(frame.Source.Path)}:{frame.Line}"
                : $"{name}  (no source)";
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

            for (int i = 0; i < frames.Count; i++)
            {
                AddRow(frames[i], isCurrent: i == 0);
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
