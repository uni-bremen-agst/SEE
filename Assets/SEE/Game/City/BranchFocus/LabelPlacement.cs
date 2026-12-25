using System.Collections.Generic;
using UnityEngine;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// Decides which of the names in the focus view are shown and where, so that none overlaps
    /// another one, the sphere of an author or a window.
    /// </summary>
    /// <remarks>
    /// Pure logic without any effect on the scene, so that it can be tested on its own.
    ///
    /// Authors come first: their name is shown whenever their sphere can be seen, moved up or down
    /// if there is no space right above it. The names of files are placed one after the other, the
    /// most important first. One without space makes way for the next one, until
    /// <see cref="MaximalCount"/> is reached or no file is left.
    ///
    /// While the camera moves, names must neither flicker nor jump. That is why the name of a file
    /// stays on the side of its building where it is as long as it can, is hidden at once if
    /// it cannot, and is shown again only after there has been some more space than needed for some
    /// time. Except for conflicting files, none makes way for a more important one.
    /// </remarks>
    internal sealed class LabelPlacement
    {
        /// <summary>
        /// How many files are named if there is space.
        /// </summary>
        internal const int MaximalCount = 20;

        /// <summary>
        /// How many files without a conflict are named if there is space, no matter how many
        /// others are.
        /// </summary>
        internal const int MinimalOthers = 8;

        /// <summary>
        /// How long there must have been space for a name before it is shown, in seconds.
        /// </summary>
        internal const float Delay = 0.35f;

        /// <summary>
        /// The space there must be around a name that is not shown yet, in pixels.
        /// </summary>
        private const float margin = 6;

        /// <summary>
        /// The space between the name of an author and the sphere, and between two such names, in
        /// pixels. A little more than <see cref="margin"/>, so that it is enough for a new name.
        /// </summary>
        private const float gap = margin + 1;

        /// <summary>
        /// The sides of a building where its name can be, as the shift of the center of the
        /// name in halves of its size: above, below, right, left. The best comes first.
        /// </summary>
        private static readonly Vector2[] sides = { new(0, 1.3f), new(0, -1.3f), new(1.15f, 0), new(-1.15f, 0) };

        /// <summary>
        /// What a name belongs to.
        /// </summary>
        internal enum Kind
        {
            /// <summary>
            /// The sphere of an author.
            /// </summary>
            Author,

            /// <summary>
            /// What the mouse points at. Its name is shown as soon as there is space.
            /// </summary>
            Hovered,

            /// <summary>
            /// A file the branch would conflict in.
            /// </summary>
            Conflict,

            /// <summary>
            /// Any other file.
            /// </summary>
            Other
        }

        /// <summary>
        /// A name.
        /// </summary>
        internal sealed class Label
        {
            /// <summary>
            /// What it belongs to.
            /// </summary>
            internal Kind Kind;

            /// <summary>
            /// The size of the name in pixels.
            /// </summary>
            internal Vector2 Size;

            /// <summary>
            /// The point on the screen it belongs to, in pixels: the roof of a building or
            /// the center of a sphere.
            /// </summary>
            internal Vector2 Anchor;

            /// <summary>
            /// The radius of the sphere in pixels; 0 for a building.
            /// </summary>
            internal float Radius;

            /// <summary>
            /// Whether <see cref="Anchor"/> can be seen.
            /// </summary>
            internal bool IsVisible;

            /// <summary>
            /// Whether the name is shown as the one of what the mouse points at instead. Until that
            /// ends, it keeps its place and no other file takes its turn.
            /// </summary>
            internal bool IsReplaced;

            /// <summary>
            /// Whether the name is to be shown.
            /// </summary>
            internal bool IsShown { get; private set; }

            /// <summary>
            /// The center of the name in pixels, if it is shown.
            /// </summary>
            internal Vector2 Center => Kind == Kind.Author ? center : Anchor + Vector2.Scale(Size / 2, sides[side]);

            /// <summary>
            /// The square around the sphere.
            /// </summary>
            internal Rect Sphere => new(Anchor - Radius * Vector2.one, 2 * Radius * Vector2.one);

            /// <summary>
            /// The index in <see cref="sides"/>.
            /// </summary>
            private int side;

            /// <summary>
            /// The center of the name of an author.
            /// </summary>
            private Vector2 center;

            /// <summary>
            /// The index of the place of the name of an author; see <see cref="CenterAt"/>.
            /// </summary>
            private int index;

            /// <summary>
            /// How long there has been space at another place, in seconds.
            /// </summary>
            private float free;

            /// <summary>
            /// The place of the name.
            /// </summary>
            /// <param name="space">The space to be added on all sides.</param>
            /// <returns>The place in pixels.</returns>
            internal Rect Place(float space) => Around(Center, space);

            /// <summary>
            /// The place of the name for a given center.
            /// </summary>
            /// <param name="middle">The center.</param>
            /// <param name="space">The space to be added on all sides.</param>
            /// <returns>The place in pixels.</returns>
            private Rect Around(Vector2 middle, float space)
            {
                Vector2 size = Size + 2 * space * Vector2.one;
                return new Rect(middle - size / 2, size);
            }

            /// <summary>
            /// Hides the name of a file if there is no space for it any more.
            /// </summary>
            /// <param name="taken">Where there is no space; its own place is added if it is shown.</param>
            /// <param name="screen">The screen.</param>
            internal void Stay(List<Rect> taken, Rect screen)
            {
                if (!IsShown || IsReplaced)
                {
                    return;
                }
                free = 0;
                IsShown = IsVisible && IsFree(Place(0), taken, screen);
                if (IsShown)
                {
                    taken.Add(Place(0));
                }
            }

            /// <summary>
            /// Shows the name of a file if there has been space for it for long enough.
            /// </summary>
            /// <param name="taken">Where there is no space; its own place is added if it is shown.</param>
            /// <param name="screen">The screen.</param>
            /// <param name="time">The time since the last call, in seconds.</param>
            internal void Appear(List<Rect> taken, Rect screen, float time)
            {
                if (IsShown)
                {
                    return;
                }
                if (!IsVisible || IsReplaced)
                {
                    free = 0;
                    return;
                }
                if (IsFree(Place(margin), taken, screen))
                {
                    free += time;
                }
                else
                {
                    free = 0;
                    FindSide(taken, screen);
                }
                IsShown = free >= Delay || Kind == Kind.Hovered && IsFree(Place(0), taken, screen);
                if (IsShown)
                {
                    taken.Add(Place(0));
                }
            }

            /// <summary>
            /// Has the name wait anew before it is shown.
            /// </summary>
            internal void Wait() => free = 0;

            /// <summary>
            /// Places the name of an author, which is shown whenever the sphere can be seen.
            /// </summary>
            /// <param name="taken">Where there is no space; its own place is added if it is shown.</param>
            /// <param name="covered">The parts of the screen that are covered by something else.</param>
            /// <param name="screen">The screen.</param>
            /// <param name="time">The time since the last call, in seconds.</param>
            internal void PlaceAuthor(List<Rect> taken, IReadOnlyList<Rect> covered, Rect screen, float time)
            {
                if (!IsVisible)
                {
                    IsShown = false;
                    return;
                }
                int count = 2 * Mathf.CeilToInt(screen.height / (Size.y + gap)) * (1 + 2 * covered.Count);
                if (IsShown && index < count && IsFree(Around(CenterAt(index, covered, screen), 0), taken, screen))
                {
                    // Goes back to a better place only after there has been space for some time.
                    int better = FindPlace(index, taken, covered, screen);
                    free = better < 0 ? 0 : free + time;
                    if (free >= Delay)
                    {
                        index = better;
                        free = 0;
                    }
                }
                else
                {
                    int found = FindPlace(count, taken, covered, screen);
                    // Without any space, such as right in front of a sphere, it covers something.
                    index = Mathf.Max(found, 0);
                    free = 0;
                }
                center = CenterAt(index, covered, screen);
                center.y = Mathf.Clamp(center.y, screen.yMin + Size.y / 2, screen.yMax - Size.y / 2);
                IsShown = true;
                taken.Add(Place(0));
            }

            /// <summary>
            /// The first place with space for the name of an author.
            /// </summary>
            /// <param name="end">The index of the first place not to be considered.</param>
            /// <param name="taken">Where there is no space.</param>
            /// <param name="covered">The parts of the screen that are covered by something else.</param>
            /// <param name="screen">The screen.</param>
            /// <returns>The index of the place; negative if there is none near the sphere.</returns>
            private int FindPlace(int end, List<Rect> taken, IReadOnlyList<Rect> covered, Rect screen)
            {
                for (int i = 0; i < end; i++)
                {
                    Vector2 middle = CenterAt(i, covered, screen);
                    if (Mathf.Abs(middle.x - Anchor.x) <= Size.x + Radius && IsFree(Around(middle, margin), taken, screen))
                    {
                        return i;
                    }
                }
                return -1;
            }

            /// <summary>
            /// The center of the name of an author at a possible place. The best places come
            /// first: right above the sphere, then one row further up, right below the sphere,
            /// two rows further up, and so on. In every row, the name is centered at
            /// the sphere, as far as the edges of the screen allow, or beside something covering it.
            /// </summary>
            /// <param name="place">The index of the place.</param>
            /// <param name="covered">The parts of the screen that are covered by something else.</param>
            /// <param name="screen">The screen.</param>
            /// <returns>The center.</returns>
            private Vector2 CenterAt(int place, IReadOnlyList<Rect> covered, Rect screen)
            {
                int columns = 1 + 2 * covered.Count;
                int row = place / columns;
                int column = place % columns;

                bool isBelow = row > 0 && row % 2 == 0;
                float shift = Radius + gap + Size.y / 2 + (isBelow ? row / 2 - 1 : (row + 1) / 2) * (Size.y + gap);
                float x = Mathf.Clamp(Anchor.x, screen.xMin + Size.x / 2 + margin, screen.xMax - Size.x / 2 - margin);
                if (column > 0)
                {
                    Rect other = covered[(column - 1) / 2];
                    float away = Size.x / 2 + gap;
                    x = column % 2 == 1 ? other.xMax + away : other.xMin - away;
                }
                return new Vector2(x, Anchor.y + (isBelow ? -shift : shift));
            }

            /// <summary>
            /// Chooses the best side with space; leaves it as it is if there is none.
            /// </summary>
            /// <param name="taken">Where there is no space.</param>
            /// <param name="screen">The screen.</param>
            private void FindSide(List<Rect> taken, Rect screen)
            {
                int current = side;
                for (side = 0; side < sides.Length; side++)
                {
                    if (IsFree(Place(margin), taken, screen))
                    {
                        return;
                    }
                }
                side = current;
            }

            /// <summary>
            /// Whether there is nothing else at a place.
            /// </summary>
            /// <param name="place">The place.</param>
            /// <param name="taken">Where there is no space.</param>
            /// <param name="screen">The screen.</param>
            /// <returns>True if the place is free and on the screen.</returns>
            private static bool IsFree(Rect place, List<Rect> taken, Rect screen)
            {
                // This is done very often. Hence, the edges are not read anew for every other place.
                float left = place.xMin;
                float right = place.xMax;
                float bottom = place.yMin;
                float top = place.yMax;
                if (left < screen.xMin || right > screen.xMax || bottom < screen.yMin || top > screen.yMax)
                {
                    return false;
                }
                for (int i = 0; i < taken.Count; i++)
                {
                    Rect other = taken[i];
                    if (other.xMin < right && other.yMin < top && other.xMax > left && other.yMax > bottom)
                    {
                        return false;
                    }
                }
                return true;
            }
        }

        /// <summary>
        /// Where there is no space; a field only to be reused.
        /// </summary>
        private readonly List<Rect> taken = new();

        /// <summary>
        /// How many files have been named in the current call of <see cref="Update"/>.
        /// </summary>
        private int shown;

        /// <summary>
        /// How many of them are without a conflict.
        /// </summary>
        private int shownOthers;

        /// <summary>
        /// Whether the camera only moves if the user wants it to. As those shown stay, names
        /// of files without a conflict must not be chosen on the way to the city.
        /// </summary>
        internal bool IsSettled = true;

        /// <summary>
        /// Whether there may be more names of files without a conflict. If not, the places of those
        /// that are not shown do not matter.
        /// </summary>
        internal bool WantsMore => IsSettled && (shown < MaximalCount || shownOthers < MinimalOthers);

        /// <summary>
        /// Places all names.
        /// </summary>
        /// <param name="labels">The names; of every kind, the most important first.</param>
        /// <param name="covered">The parts of the screen that are covered by something else.</param>
        /// <param name="screen">The screen.</param>
        /// <param name="time">The time since the last call, in seconds.</param>
        internal void Update(IReadOnlyList<Label> labels, IReadOnlyList<Rect> covered, Rect screen, float time)
        {
            taken.Clear();
            shown = 0;
            shownOthers = 0;
            for (int i = 0; i < covered.Count; i++)
            {
                taken.Add(covered[i]);
            }
            for (int i = 0; i < labels.Count; i++)
            {
                Label label = labels[i];
                if (label.Kind == Kind.Author && label.IsVisible)
                {
                    label.IsVisible = CanBeSeen(label.Sphere, covered, screen);
                    if (label.IsVisible)
                    {
                        taken.Add(label.Sphere);
                    }
                }
            }
            for (int i = 0; i < labels.Count; i++)
            {
                if (labels[i].Kind == Kind.Author)
                {
                    labels[i].PlaceAuthor(taken, covered, screen, time);
                }
            }
            UpdateFiles(labels, Kind.Hovered, screen, time);
            UpdateFiles(labels, Kind.Conflict, screen, time);

            // Those shown come first, so that they do not have to make way.
            for (int i = 0; i < labels.Count; i++)
            {
                if (labels[i].Kind == Kind.Other)
                {
                    labels[i].Stay(taken, screen);
                    Count(labels[i]);
                }
            }
            for (int i = 0; i < labels.Count; i++)
            {
                if (labels[i].Kind == Kind.Other && !labels[i].IsShown)
                {
                    if (WantsMore)
                    {
                        labels[i].Appear(taken, screen, time);
                        Count(labels[i]);
                    }
                    else
                    {
                        labels[i].Wait();
                    }
                }
            }
        }

        /// <summary>
        /// Places all names of a kind, of which the more important ones may replace others.
        /// </summary>
        /// <param name="labels">The names, the most important first.</param>
        /// <param name="kind">The kind.</param>
        /// <param name="screen">The screen.</param>
        /// <param name="time">The time since the last call, in seconds.</param>
        private void UpdateFiles(IReadOnlyList<Label> labels, Kind kind, Rect screen, float time)
        {
            for (int i = 0; i < labels.Count; i++)
            {
                if (labels[i].Kind == kind)
                {
                    labels[i].Stay(taken, screen);
                    labels[i].Appear(taken, screen, time);
                    Count(labels[i]);
                }
            }
        }

        /// <summary>
        /// Counts the name of a file if it is shown.
        /// </summary>
        /// <param name="label">The name.</param>
        private void Count(Label label)
        {
            if (label.IsShown && label.Kind != Kind.Hovered)
            {
                shown++;
                if (label.Kind == Kind.Other)
                {
                    shownOthers++;
                }
            }
        }

        /// <summary>
        /// Whether a part of a sphere is on the screen and not covered.
        /// </summary>
        /// <param name="sphere">The square around the sphere.</param>
        /// <param name="covered">The parts of the screen that are covered by something else.</param>
        /// <param name="screen">The screen.</param>
        /// <returns>True if it can be seen.</returns>
        private static bool CanBeSeen(Rect sphere, IReadOnlyList<Rect> covered, Rect screen)
        {
            if (!sphere.Overlaps(screen))
            {
                return false;
            }
            for (int i = 0; i < covered.Count; i++)
            {
                if (covered[i].Contains(sphere.min) && covered[i].Contains(sphere.max))
                {
                    return false;
                }
            }
            return true;
        }
    }
}
