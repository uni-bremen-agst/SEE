using SEE.Controls.Modifiers;
using SEE.Extensions;
using SEE.Factories;
using SEE.Utils;
using SEE.VCS;
using System.Collections.Generic;
using UnityEngine;

namespace SEE.Game.City
{
    /// <summary>
    /// Marks the files of a <see cref="BranchCity"/> that the selected branch would
    /// conflict in if merged with another active branch: a magenta beam above each
    /// of them, and a line in its tooltip naming the other branches.
    /// </summary>
    /// <remarks>
    /// The beams are made by a <see cref="MarkerFactory"/> of their own, sized by
    /// the <see cref="MarkerAttributes"/> of the city, but magenta, unlike the beams
    /// of a transition (green, yellow and black) and the icon marking files with
    /// several authors (yellow). A beam is a child of its game node, put above the
    /// node and whatever already stands on it, so it does not hide any of those
    /// markers. As the beams of a transition do, they blink, because
    /// <see cref="MarkerFactory"/> animates their material: a known limitation.
    ///
    /// The markers are local to the player: they are neither sent to the other
    /// players nor saved.
    ///
    /// The markers are always looked for among the current descendants of the
    /// city to be removed, not only among those created: a redraw may have
    /// destroyed them, or created the game nodes anew. Must be used on the main
    /// thread.
    /// </remarks>
    internal sealed class MergeConflictMarkers
    {
        /// <summary>
        /// The color of the beams.
        /// </summary>
        private static readonly Color beamColor = Color.magenta;

        /// <summary>
        /// The name of the game object of a beam, which tells it from the beams of
        /// a transition.
        /// </summary>
        internal const string BeamName = "MERGE_CONFLICT_NODE";

        /// <summary>
        /// Makes the beams; created at the first marking, with the size of the
        /// beams the city then asks for, and kept, so that the material of the
        /// beams and its animation are made only once.
        /// </summary>
        private MarkerFactory factory;

        /// <summary>
        /// Marks the game nodes of <paramref name="city"/> named after a path of
        /// <paramref name="conflicts"/>, after removing all markers there were.
        /// </summary>
        /// <param name="city">The game object of the city.</param>
        /// <param name="conflicts">The other branches per conflicting path, as
        /// <see cref="SelectedBranchConflicts.ByFile"/> gives them.</param>
        /// <param name="markerAttributes">The size of the beams.</param>
        /// <param name="withoutGameNode">How many paths have no game node.</param>
        /// <returns>How many game nodes were marked.</returns>
        internal int Show(GameObject city, IReadOnlyDictionary<string, IReadOnlyList<string>> conflicts,
                          MarkerAttributes markerAttributes, out int withoutGameNode)
        {
            RemoveBeams(city);
            factory ??= new MarkerFactory(new MarkerAttributes(markerAttributes.MarkerHeight,
                                                               markerAttributes.MarkerWidth,
                                                               beamColor, beamColor, beamColor));

            // The ID of a node, which a game node is named after, is the path of its file.
            Dictionary<string, GameObject> gameNodes = new();
            foreach (GameObject gameNode in city.FindAllDescendantsWithTag(Tags.Node))
            {
                gameNodes[gameNode.name] = gameNode;
            }

            HashSet<ShowMergeConflicts> kept = new();
            int marked = 0;
            withoutGameNode = 0;
            foreach (KeyValuePair<string, IReadOnlyList<string>> conflict in conflicts)
            {
                if (!gameNodes.TryGetValue(conflict.Key, out GameObject gameNode))
                {
                    withoutGameNode++;
                    continue;
                }
                GameObject beam = factory.MarkBorn(gameNode);
                beam.name = BeamName;
                // Hovering over the beam is to be hovering over its game node.
                if (beam.TryGetComponent(out Collider collider))
                {
                    Destroyer.Destroy(collider);
                }
                // One already there is kept rather than destroyed and added anew,
                // destruction being put off to the end of the frame.
                ShowMergeConflicts tooltipLine = gameNode.AddOrGetComponent<ShowMergeConflicts>();
                tooltipLine.Message = SelectedBranchConflicts.HoverLine(conflict.Value);
                kept.Add(tooltipLine);
                marked++;
            }

            foreach (ShowMergeConflicts tooltipLine in city.GetComponentsInChildren<ShowMergeConflicts>(true))
            {
                if (!kept.Contains(tooltipLine))
                {
                    Withdraw(tooltipLine);
                }
            }
            return marked;
        }

        /// <summary>
        /// Removes all markers from <paramref name="city"/>.
        /// </summary>
        /// <param name="city">The game object of the city; may already be destroyed.</param>
        internal void Remove(GameObject city)
        {
            if (city == null)
            {
                return;
            }
            RemoveBeams(city);
            foreach (ShowMergeConflicts tooltipLine in city.GetComponentsInChildren<ShowMergeConflicts>(true))
            {
                Withdraw(tooltipLine);
            }
        }

        /// <summary>
        /// Destroys the beams found among the descendants of <paramref name="city"/>.
        /// </summary>
        /// <param name="city">The game object of the city.</param>
        private void RemoveBeams(GameObject city)
        {
            // Forgets the beams it made and destroys those still there.
            factory?.Clear();
            foreach (GameObject beam in city.FindAllDescendantsWithTag(Tags.Decoration))
            {
                if (beam != null && beam.name == BeamName)
                {
                    // Detached first: it is destroyed only at the end of the frame
                    // and a new beam would otherwise be put above it.
                    beam.transform.SetParent(null);
                    Destroyer.Destroy(beam);
                }
            }
        }

        /// <summary>
        /// Restores the tooltip of the game node of <paramref name="tooltipLine"/>
        /// and destroys it.
        /// </summary>
        /// <param name="tooltipLine">The tooltip line to be removed.</param>
        private static void Withdraw(ShowMergeConflicts tooltipLine)
        {
            if (tooltipLine != null)
            {
                tooltipLine.Withdraw();
                Destroyer.Destroy(tooltipLine);
            }
        }
    }
}
