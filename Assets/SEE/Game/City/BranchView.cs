using HighlightPlus;
using SEE.Components.GameNodes.BranchCity;
using SEE.Controls.Interactables;
using SEE.Extensions;
using SEE.Factories;
using SEE.Game.Operator;
using SEE.Utils;
using SEE.VCS;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace SEE.Game.City
{
    /// <summary>
    /// Shows a <see cref="BranchCity"/> as seen by one branch: the game nodes that
    /// <see cref="BranchViewSelection"/> keeps stay as they are; all others are
    /// hidden, with everything attached to them, or, if so chosen, grayed and made
    /// semi-transparent, their decorations hidden. Only the spheres of the authors
    /// of the branch stay, linked all the time to the files they changed there.
    /// Nothing is moved, and everything is put back as it was by <see cref="Restore"/>.
    /// </summary>
    /// <remarks>
    /// <b>Hiding.</b> A game object is hidden by deactivating it. Other mechanisms
    /// of SEE that show and hide do it otherwise, so that they do not interfere:
    /// hiding by the player (<c>HideAction</c>) switches renderers and colliders
    /// off, the LOD culling is done by a <see cref="LODGroup"/>, and the edges of
    /// authors are switched on and off on hovering through their
    /// <see cref="LineRenderer"/>. An object hidden both by one of them and by the
    /// branch view stays hidden until both have shown it again. Of a subtree of game
    /// nodes holding no kept file, only its topmost game node is deactivated.
    /// Only active objects are deactivated, and only those that still exist and are
    /// still inactive are activated again.
    ///
    /// While the view is shown, the queries by tag, such as
    /// <see cref="GameObject.FindGameObjectsWithTag(string)"/>, do not see the hidden
    /// game nodes, spheres and edges, as they see no inactive object; the commands
    /// of SEE built on them, such as hiding all game nodes, leave them out.
    ///
    /// A deactivated game node loses the animations under way of its
    /// <see cref="NodeOperator"/>, which a transition waits for. The view must
    /// therefore be restored before a transition starts and shown again once it
    /// has ended, as <see cref="BranchCity"/> does.
    ///
    /// <b>Edges of authors.</b> Every <see cref="AuthorEdge"/> is hidden, whatever
    /// the hovering does with its line. The lines of the view are drawn by
    /// <see cref="BranchViewEdge"/>s of its own, which nothing else shows or hides,
    /// so that the setting <see cref="BranchCity.ShowAuthorEdges"/> is left as it is.
    ///
    /// <b>Graying.</b> A game node is grayed by replacing the material of its
    /// renderer with a gray material of the city, and restored by putting its own
    /// material back. Its own material is never changed, so its color, transparency
    /// and any animation of them are found again as they were. A material is put
    /// back only if the renderer still has the gray one: if something else has
    /// replaced it meanwhile, as a transition may, that material is left alone. The
    /// <see cref="NodeOperator"/> of a game node copies the material of its renderer
    /// when it is enabled, so every game node to be grayed is given its operator
    /// first, which then copies its own material and not the gray one. The
    /// decorations of a grayed game node, its antennas, the label with its name and
    /// the markers of transitions, are hidden as above; the label shown on hovering
    /// is left to its <see cref="LabelOperator"/>.
    ///
    /// <b>Markers of several authors.</b> The marker of a game node not kept, hidden
    /// or grayed, is switched off and, on restoring, switched on again as the
    /// settings of the city say, by <see cref="AuthorRef.UpdateConflictVisibility"/>.
    /// <c>HighlightEffect</c> draws it as a game object of its own at the root of
    /// the scene, which deactivating the game node does not hide; see
    /// <see cref="Change"/> for the order this needs.
    ///
    /// <b>Changes.</b> A new view changes only what differs from the one shown
    /// before. Every game node activated again is enabled anew, its
    /// <see cref="NodeOperator"/> included, and registers anew with the XR
    /// interaction manager, which warns once per game node, as SEE lists the
    /// collider of a game node twice for its interactable
    /// (<c>InteractionDecorator.AddGeneralComponents</c>); so game objects are
    /// activated only where they must be.
    ///
    /// The gray material is a copy of the material of game nodes switched to
    /// transparent, which its shader allows for each material. In the editor, the
    /// variant of the shader this needs is compiled when first used. A build keeps
    /// only the variants its material assets use, and none uses this one, so in a
    /// build the gray is opaque, with a warning on the console: a build needs a
    /// real transparent material in Resources to show the game nodes transparent.
    ///
    /// Must be used on the main thread; local to the player.
    /// </remarks>
    internal sealed class BranchView
    {
        /// <summary>
        /// What <see cref="Show"/> has done, for the console.
        /// </summary>
        internal sealed class Outcome
        {
            /// <summary>
            /// The game nodes hidden, those beneath them not counted.
            /// </summary>
            internal int Hidden;

            /// <summary>
            /// The game nodes grayed.
            /// </summary>
            internal int Grayed;

            /// <summary>
            /// The author spheres left visible.
            /// </summary>
            internal int VisibleSpheres;

            /// <summary>
            /// All author spheres.
            /// </summary>
            internal int Spheres;

            /// <summary>
            /// The lines drawn from spheres to files.
            /// </summary>
            internal int Lines;

            /// <summary>
            /// The game objects deactivated by this change.
            /// </summary>
            internal int Deactivated;

            /// <summary>
            /// The game objects activated again by this change.
            /// </summary>
            internal int Activated;
        }

        /// <summary>
        /// The color of the grayed game nodes; its alpha is used only if the gray
        /// material can be transparent.
        /// </summary>
        private static readonly Color gray = new(0.5f, 0.5f, 0.5f, 0.25f);

        /// <summary>
        /// The keyword of the shader of game nodes for a transparent surface.
        /// </summary>
        private const string transparentKeyword = "_SURFACE_TYPE_TRANSPARENT";

        /// <summary>
        /// The prefix of the names of the label shown on hovering and of its line,
        /// which <see cref="LabelOperator"/> shows and hides.
        /// </summary>
        private const string hoverLabelPrefix = "Label ";

        /// <summary>
        /// The prefix of the names of the <see cref="BranchViewEdge"/>s.
        /// </summary>
        private const string edgePrefix = "BranchView:";

        /// <summary>
        /// The gray material; created when first needed.
        /// </summary>
        private Material grayMaterial;

        /// <summary>
        /// Whether <see cref="grayMaterial"/> is transparent rather than opaque.
        /// </summary>
        internal bool IsTransparent { get; private set; }

        /// <summary>
        /// The own material of each grayed renderer.
        /// </summary>
        private readonly Dictionary<Renderer, Material> ownMaterials = new();

        /// <summary>
        /// The game objects deactivated.
        /// </summary>
        private readonly HashSet<GameObject> deactivated = new();

        /// <summary>
        /// The files whose marker of several authors was switched off.
        /// </summary>
        private readonly HashSet<AuthorRef> marksOff = new();

        /// <summary>
        /// The game objects of the <see cref="BranchViewEdge"/>s.
        /// </summary>
        private readonly List<GameObject> edges = new();

        /// <summary>
        /// The game nodes of <paramref name="city"/> by the ID of their node, which
        /// they are named after, and the ID of the parent of each, the game node
        /// above it in the hierarchy; null for a root.
        /// </summary>
        /// <param name="city">The game object of the city.</param>
        /// <param name="parentOf">The ID of the parent of each game node.</param>
        /// <returns>The game nodes by ID.</returns>
        internal static Dictionary<string, GameObject> GameNodes(GameObject city,
                                                                 out Dictionary<string, string> parentOf)
        {
            Dictionary<string, GameObject> result = new();
            parentOf = new Dictionary<string, string>();
            foreach (GameObject gameNode in city.FindAllDescendantsWithTag(Tags.Node))
            {
                result[gameNode.name] = gameNode;
                string parent = null;
                Transform ancestor = gameNode.transform.parent;
                while (ancestor != null && ancestor != city.transform)
                {
                    if (ancestor.CompareTag(Tags.Node))
                    {
                        parent = ancestor.name;
                        break;
                    }
                    ancestor = ancestor.parent;
                }
                parentOf[gameNode.name] = parent;
            }
            return result;
        }

        /// <summary>
        /// Shows <paramref name="city"/> as <paramref name="nodes"/> and
        /// <paramref name="authors"/> say, changing only what differs from the view
        /// shown before, if any; see the remarks on the order of the changes.
        /// </summary>
        /// <param name="city">The game object of the city.</param>
        /// <param name="gameNodes">Its game nodes by ID; see <see cref="GameNodes"/>.</param>
        /// <param name="nodes">Which game nodes are kept.</param>
        /// <param name="authors">Which spheres are kept and which lines are drawn.</param>
        /// <param name="grayOthers">Whether the game nodes not kept are grayed rather
        /// than hidden.</param>
        /// <param name="minimalLineWidth">The width of a line for which the city has no
        /// edge of its own.</param>
        /// <returns>What was done.</returns>
        internal Outcome Show(GameObject city, IReadOnlyDictionary<string, GameObject> gameNodes,
                              BranchViewSelection nodes, BranchAuthorSelection authors, bool grayOthers,
                              float minimalLineWidth)
        {
            Outcome outcome = new();
            HashSet<GameObject> inactive = new();
            HashSet<AuthorRef> marksToBeOff = new();
            HashSet<Renderer> grays = new();

            foreach (string id in nodes.Others)
            {
                if (!gameNodes.TryGetValue(id, out GameObject gameNode))
                {
                    continue;
                }
                if (gameNode.TryGetComponent(out AuthorRef authorRef))
                {
                    marksToBeOff.Add(authorRef);
                }
                if (!grayOthers)
                {
                    continue;
                }
                if (gameNode.TryGetNode(out _) && gameNode.TryGetComponent(out Renderer renderer))
                {
                    grays.Add(renderer);
                }
                foreach (Transform child in gameNode.transform)
                {
                    if ((child.CompareTag(Tags.Decoration) || child.CompareTag(Tags.Text))
                        && !child.name.StartsWith(hoverLabelPrefix))
                    {
                        inactive.Add(child.gameObject);
                    }
                }
            }
            if (!grayOthers)
            {
                foreach (string id in nodes.TopmostOthers)
                {
                    if (gameNodes.TryGetValue(id, out GameObject gameNode))
                    {
                        inactive.Add(gameNode);
                    }
                }
            }

            // The spheres and edges are children of the city itself.
            Dictionary<string, AuthorSphere> spheres = new();
            foreach (AuthorSphere sphere in city.GetComponentsInChildren<AuthorSphere>(includeInactive: true))
            {
                outcome.Spheres++;
                string author = sphere.Author?.ToString();
                if (author != null && authors.VisibleAuthors.Contains(author))
                {
                    spheres[author] = sphere;
                    outcome.VisibleSpheres++;
                }
                else
                {
                    inactive.Add(sphere.gameObject);
                }
            }
            // The width of the edge of the city from a sphere to a file, if any, so
            // that a line of the view looks the same.
            Dictionary<(AuthorSphere, GameObject), float> widths = new();
            foreach (AuthorEdge edge in city.GetComponentsInChildren<AuthorEdge>(includeInactive: true))
            {
                if (edge.AuthorSphere != null && edge.FileNode != null)
                {
                    widths[(edge.AuthorSphere, edge.FileNode.gameObject)] = edge.Width;
                }
                inactive.Add(edge.gameObject);
            }

            Change(inactive, marksToBeOff, grays, outcome);
            outcome.Grayed = ownMaterials.Count;
            if (!grayOthers)
            {
                outcome.Hidden = nodes.TopmostOthers.Count;
            }
            DrawLines(city, gameNodes, authors, spheres, widths, minimalLineWidth, outcome);
            return outcome;
        }

        /// <summary>
        /// Puts everything back as it was before <see cref="Show"/>: destroys the
        /// lines of the view, activates the game objects deactivated that still
        /// exist and are still inactive, gives every grayed game node its own
        /// material back if it still has the gray one, and switches the markers of
        /// several authors on again as the city says. Whatever has been destroyed
        /// meanwhile is passed over.
        /// </summary>
        /// <returns>How many game objects were activated again.</returns>
        internal int Restore()
        {
            Outcome outcome = new();
            Change(new HashSet<GameObject>(), new HashSet<AuthorRef>(), new HashSet<Renderer>(), outcome);
            return outcome.Activated;
        }

        /// <summary>
        /// Brings the city from the view shown, as remembered, to the one given,
        /// touching only what differs.
        /// </summary>
        /// <remarks>
        /// The order matters. The marker of several authors is drawn by
        /// <c>HighlightEffect</c> as a game object of its own at the root of the
        /// scene, outside the hierarchy of the game node, which a disabled effect
        /// neither moves nor hides any more: it is therefore switched off and
        /// hidden at once before its game node is deactivated, and switched on
        /// again only once its game node is active again. Game objects are
        /// deactivated before others are activated, so that a game object beneath
        /// one that is to be hidden now is not enabled for nothing, which would
        /// register it anew with the XR interaction manager, among others.
        /// </remarks>
        /// <param name="inactive">The game objects to be inactive.</param>
        /// <param name="marksToBeOff">The files whose marker of several authors is to be off.</param>
        /// <param name="grays">The renderers to be gray.</param>
        /// <param name="outcome">Counts what was changed.</param>
        private void Change(HashSet<GameObject> inactive, HashSet<AuthorRef> marksToBeOff, HashSet<Renderer> grays,
                            Outcome outcome)
        {
            foreach (GameObject line in edges)
            {
                if (line != null)
                {
                    Destroyer.Destroy(line);
                }
            }
            edges.Clear();

            // Markers off, before their game nodes are deactivated.
            foreach (AuthorRef authorRef in marksToBeOff)
            {
                if (!marksOff.Contains(authorRef) && SwitchMarkOff(authorRef))
                {
                    marksOff.Add(authorRef);
                }
            }

            // Deactivated first, then activated.
            foreach (GameObject gameObject in inactive)
            {
                if (!deactivated.Contains(gameObject) && gameObject.activeSelf)
                {
                    Unhover(gameObject);
                    gameObject.SetActive(false);
                    deactivated.Add(gameObject);
                    outcome.Deactivated++;
                }
            }
            List<GameObject> toBeActivated = new();
            foreach (GameObject gameObject in deactivated)
            {
                if (!inactive.Contains(gameObject))
                {
                    toBeActivated.Add(gameObject);
                }
            }
            foreach (GameObject gameObject in toBeActivated)
            {
                deactivated.Remove(gameObject);
                if (gameObject != null && !gameObject.activeSelf)
                {
                    gameObject.SetActive(true);
                    outcome.Activated++;
                }
            }
            // Those destroyed meanwhile are forgotten.
            deactivated.RemoveWhere(gameObject => gameObject == null);

            // Own materials back, then gray ones.
            List<Renderer> toBeRestored = new();
            foreach (KeyValuePair<Renderer, Material> entry in ownMaterials)
            {
                if (entry.Key == null || !grays.Contains(entry.Key))
                {
                    toBeRestored.Add(entry.Key);
                }
            }
            foreach (Renderer renderer in toBeRestored)
            {
                if (renderer != null && renderer.sharedMaterial == grayMaterial)
                {
                    renderer.sharedMaterial = ownMaterials[renderer];
                }
                ownMaterials.Remove(renderer);
            }
            if (grays.Count > 0)
            {
                grayMaterial ??= NewGrayMaterial();
                // The city may have been moved since the last time.
                GameObject city = null;
                foreach (Renderer renderer in grays)
                {
                    city ??= renderer.gameObject.GetCodeCity();
                    if (ownMaterials.ContainsKey(renderer))
                    {
                        continue;
                    }
                    // Copies the own material, if it is enabled now; see the remarks
                    // on the class.
                    renderer.gameObject.NodeOperator();
                    ownMaterials[renderer] = renderer.sharedMaterial;
                    renderer.sharedMaterial = grayMaterial;
                }
                if (city != null)
                {
                    Portal.GetDimensions(city, out Vector2 leftFront, out Vector2 rightBack);
                    Portal.SetPortal(grayMaterial, leftFront, rightBack);
                }
            }

            // Markers on again, now that their game nodes are active.
            List<AuthorRef> toBeSwitchedOn = new();
            foreach (AuthorRef authorRef in marksOff)
            {
                if (!marksToBeOff.Contains(authorRef))
                {
                    toBeSwitchedOn.Add(authorRef);
                }
            }
            foreach (AuthorRef authorRef in toBeSwitchedOn)
            {
                marksOff.Remove(authorRef);
                if (authorRef != null)
                {
                    authorRef.UpdateConflictVisibility();
                }
            }
            marksOff.RemoveWhere(authorRef => authorRef == null);
        }

        /// <summary>
        /// Switches the marker of several authors of <paramref name="authorRef"/> off
        /// and hides it at once, if it is on.
        /// </summary>
        /// <param name="authorRef">The file.</param>
        /// <returns>True if it was on.</returns>
        private static bool SwitchMarkOff(AuthorRef authorRef)
        {
            if (authorRef == null
                || !authorRef.TryGetComponent(out HighlightEffect effect) || !effect.iconFX
                || !authorRef.TryGetComponent(out NodeOperator nodeOperator))
            {
                return false;
            }
            nodeOperator.DisableDynamicMark();
            // Hides the game object of the marker now rather than when the effect is
            // next rendered, which it may never be if its game node is deactivated.
            effect.UpdateMaterialProperties();
            return true;
        }

        /// <summary>
        /// Ends the hovering of every hovered object at or beneath
        /// <paramref name="gameObject"/>, which is about to be deactivated: Unity
        /// tells no object deactivated under the mouse that the mouse has left it.
        /// </summary>
        /// <param name="gameObject">The game object.</param>
        private static void Unhover(GameObject gameObject)
        {
            List<InteractableObject> hovered = new();
            foreach (InteractableObject interactable in InteractableObject.HoveredObjects)
            {
                if (interactable != null && interactable.transform.IsChildOf(gameObject.transform))
                {
                    hovered.Add(interactable);
                }
            }
            foreach (InteractableObject interactable in hovered)
            {
                interactable.SetHoverFlags(0, true);
            }
        }

        /// <summary>
        /// Draws the lines of the view.
        /// </summary>
        /// <param name="city">The game object of the city.</param>
        /// <param name="gameNodes">Its game nodes by ID.</param>
        /// <param name="authors">Which lines are drawn.</param>
        /// <param name="spheres">The visible spheres by author.</param>
        /// <param name="widths">The width of the edge of the city from a sphere to a file.</param>
        /// <param name="minimalLineWidth">The width of a line for which the city has no
        /// edge of its own.</param>
        /// <param name="outcome">Counts the lines.</param>
        private void DrawLines(GameObject city, IReadOnlyDictionary<string, GameObject> gameNodes,
                               BranchAuthorSelection authors, Dictionary<string, AuthorSphere> spheres,
                               Dictionary<(AuthorSphere, GameObject), float> widths, float minimalLineWidth,
                               Outcome outcome)
        {
            foreach (BranchAuthorSelection.Link link in authors.Links)
            {
                if (!spheres.TryGetValue(link.Author, out AuthorSphere sphere)
                    || !gameNodes.TryGetValue(link.File, out GameObject file)
                    || !file.activeInHierarchy)
                {
                    continue;
                }
                if (!widths.TryGetValue((sphere, file), out float width))
                {
                    width = minimalLineWidth;
                }
                GameObject line = new(edgePrefix + link.Author + ":" + link.File)
                {
                    // Destroyed with the spheres and edges when the city is reset or
                    // drawn anew.
                    tag = Tags.Decoration
                };
                line.transform.SetParent(city.transform, worldPositionStays: true);
                line.AddComponent<BranchViewEdge>().Draw(sphere.transform, file, width, sphere.LineMaterial);
                edges.Add(line);
                outcome.Lines++;
            }
        }

        /// <summary>
        /// Destroys the gray material, once the city is gone.
        /// </summary>
        internal void Dispose()
        {
            if (grayMaterial != null)
            {
                Destroyer.Destroy(grayMaterial);
                grayMaterial = null;
            }
        }

        /// <summary>
        /// A new gray material, transparent if the shader of game nodes can be;
        /// otherwise opaque, and a warning says why.
        /// </summary>
        /// <returns>The material.</returns>
        private Material NewGrayMaterial()
        {
            Material result = MaterialsFactory.New(MaterialsFactory.ShaderType.OpaqueMetallic, gray);
            result.name = "BranchViewGray";
            IsTransparent = TryMakeTransparent(result, out string reason);
            if (!IsTransparent)
            {
                result.color = gray.WithAlpha(1);
                Debug.LogWarning($"Branch view: the other buildings are grayed but opaque, not transparent: "
                                 + $"{reason}.\n");
            }
            return result;
        }

        /// <summary>
        /// Switches <paramref name="material"/> to a transparent surface, as the
        /// inspector of Unity does for a material whose shader allows it, if the
        /// variant of the shader needed is available.
        /// </summary>
        /// <param name="material">The material.</param>
        /// <param name="reason">Why it cannot be done, if it cannot.</param>
        /// <returns>True if the material is now transparent.</returns>
        private static bool TryMakeTransparent(Material material, out string reason)
        {
            if (!material.HasProperty("_Surface"))
            {
                reason = $"the shader {material.shader.name} does not let a material choose its surface";
                return false;
            }
            LocalKeyword keyword = new(material.shader, transparentKeyword);
            if (!keyword.isValid)
            {
                reason = $"the shader {material.shader.name} has no keyword {transparentKeyword}";
                return false;
            }
            if (!Application.isEditor)
            {
                reason = "a build keeps only the variants of a shader its materials use, and none uses "
                    + "the transparent one; a transparent material in Resources is needed for that";
                return false;
            }
            material.SetFloat("_Surface", 1);
            // Alpha blending.
            material.SetFloat("_Blend", 0);
            material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
            material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
            material.SetFloat("_ZWrite", 0);
            material.EnableKeyword(keyword);
            material.SetOverrideTag("RenderType", "Transparent");
            material.renderQueue = (int)RenderQueue.Transparent;
            // Outside the portal, the alpha is zero and the pixel is clipped; inside,
            // the alpha of the color must not be clipped.
            material.SetFloat("_Cutoff", 0.01f);
            reason = null;
            return true;
        }
    }
}
