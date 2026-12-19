using SEE.Extensions;
using SEE.Factories;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SEE.Game.City
{
    /// <summary>
    /// Shows a <see cref="BranchCity"/> as seen by one branch: the game nodes of the
    /// files of the branch keep their look, all other game nodes, directories
    /// included, are made gray and semi-transparent, so that they still give the
    /// context.
    /// </summary>
    /// <remarks>
    /// A game node is grayed by replacing the material of its renderer with a gray
    /// material of the city, and restored by putting its own material back. Its own
    /// material is never changed, so its color, transparency and any animation of
    /// them are found again as they were. A material is put back only if the
    /// renderer still has the gray one: if something else has replaced it meanwhile,
    /// as a transition may, that material is left alone. Game nodes destroyed by a
    /// redraw are simply passed over.
    ///
    /// The <see cref="Game.Operator.NodeOperator"/> of a game node copies the
    /// material of its renderer when it is enabled. Every game node to be grayed is
    /// therefore given its operator first, so that the operator copies the game
    /// node's own material and not the gray one.
    ///
    /// The gray material is a copy of the material of game nodes switched to
    /// transparent, which its shader allows for each material. In the editor, the
    /// variant of the shader this needs is compiled when first used. A build keeps
    /// only the variants its material assets use, and none uses this one, so in a
    /// build the gray is opaque, with a warning on the console: a build needs a
    /// real transparent material in Resources to show the game nodes transparent.
    ///
    /// Markers, labels and highlights are children of a game node or drawn by
    /// <c>HighlightEffect</c>, and keep their look. Must be used on the main thread;
    /// local to the player.
    /// </remarks>
    internal sealed class BranchView
    {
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
        /// Grays every game node of <paramref name="city"/> not named after one of
        /// <paramref name="paths"/>, after restoring those grayed before.
        /// </summary>
        /// <param name="city">The game object of the city.</param>
        /// <param name="paths">The files of the branch; the ID of the node of a game
        /// node, which it is named after, is the path of its file.</param>
        /// <param name="kept">How many game nodes are files of the branch.</param>
        /// <returns>How many game nodes were grayed.</returns>
        internal int Show(GameObject city, ICollection<string> paths, out int kept)
        {
            Restore();
            grayMaterial ??= NewGrayMaterial();
            // The city may have been moved since the last time.
            Portal.GetDimensions(city, out Vector2 leftFront, out Vector2 rightBack);
            Portal.SetPortal(grayMaterial, leftFront, rightBack);

            kept = 0;
            int grayed = 0;
            foreach (GameObject gameNode in city.FindAllDescendantsWithTag(Tags.Node))
            {
                if (paths.Contains(gameNode.name))
                {
                    kept++;
                    continue;
                }
                if (!gameNode.TryGetNode(out _) || !gameNode.TryGetComponent(out Renderer renderer))
                {
                    continue;
                }
                // Copies the own material, if it is enabled now; see the remarks.
                gameNode.NodeOperator();
                ownMaterials[renderer] = renderer.sharedMaterial;
                renderer.sharedMaterial = grayMaterial;
                grayed++;
            }
            return grayed;
        }

        /// <summary>
        /// Gives every grayed game node its own material back, if it still has the
        /// gray one and still exists.
        /// </summary>
        internal void Restore()
        {
            foreach (KeyValuePair<Renderer, Material> entry in ownMaterials)
            {
                if (entry.Key != null && entry.Key.sharedMaterial == grayMaterial)
                {
                    entry.Key.sharedMaterial = entry.Value;
                }
            }
            ownMaterials.Clear();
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
