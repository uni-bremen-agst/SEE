using SEE.Components.GameNodes.BranchCity;
using SEE.Extensions;
using SEE.Factories;
using SEE.Utils;
using SEE.VCS;
using System.Collections.Generic;
using UnityEngine;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// Makes the city readable in the focus view: a dark ground, a color for every author,
    /// small spheres behind the city and thin lines.
    /// </summary>
    /// <remarks>
    /// Colors are set by a <see cref="MaterialPropertyBlock"/> of the renderer, which takes
    /// precedence over the material without changing it. That way, neither the
    /// <see cref="Operator.NodeOperator"/>, which animates the color of the material on
    /// selecting, nor <see cref="BranchView"/>, which exchanges the material,
    /// nor <see cref="AuthorSphere.LineMaterial"/>, which copies its color, gets in touch with them.
    /// </remarks>
    internal sealed class FocusStyle
    {
        /// <summary>
        /// The color of the ground, which holds all buildings.
        /// </summary>
        private static readonly Color groundColor = new(0, 0.10f, 0.26f);

        /// <summary>
        /// The color of the innermost directories.
        /// </summary>
        private static readonly Color innermostColor = new(0.03f, 0.27f, 0.58f);

        /// <summary>
        /// The number of levels of directories that differ in their color.
        /// </summary>
        private const int levels = 6;

        /// <summary>
        /// How much of the color of the author a line has; the rest is the color of the ground.
        /// </summary>
        /// <remarks>
        /// Not transparent, because a build would lack the variant of the shader needed for it.
        /// </remarks>
        private const float lineStrength = 0.5f;

        /// <summary>
        /// The prefix of the name of the label of a sphere and of the one shown on hovering.
        /// </summary>
        private const string labelPrefix = "Label ";

        /// <summary>
        /// The property of the shaders of nodes and spheres for the color.
        /// </summary>
        private static readonly int colorProperty = Shader.PropertyToID("_Color");

        /// <summary>
        /// A sphere and how it was before.
        /// </summary>
        private readonly struct Sphere
        {
            /// <summary>
            /// The transform of the sphere.
            /// </summary>
            internal readonly Transform Transform;

            /// <summary>
            /// Its original position relative to its parent.
            /// </summary>
            internal readonly Vector3 LocalPosition;

            /// <summary>
            /// Its original position in the world.
            /// </summary>
            internal readonly Vector3 Position;

            /// <summary>
            /// Its original scale.
            /// </summary>
            internal readonly Vector3 LocalScale;

            /// <summary>
            /// Its original radius in the world.
            /// </summary>
            internal readonly float Radius;

            /// <summary>
            /// Constructor.
            /// </summary>
            /// <param name="transform">The transform of the sphere.</param>
            internal Sphere(Transform transform)
            {
                Transform = transform;
                LocalPosition = transform.localPosition;
                Position = transform.position;
                LocalScale = transform.localScale;
                Radius = transform.lossyScale.y / 2;
            }
        }

        /// <summary>
        /// The original property blocks of the renderers colored; null for none.
        /// </summary>
        private readonly Dictionary<Renderer, MaterialPropertyBlock> blocks = new();

        /// <summary>
        /// The renderers switched off.
        /// </summary>
        private readonly List<Renderer> hidden = new();

        /// <summary>
        /// The spheres in the order of their authors.
        /// </summary>
        private readonly List<Sphere> spheres = new();

        /// <summary>
        /// The lines changed, with their material, width and colors before.
        /// </summary>
        private readonly List<(BranchViewEdge Edge, LineRenderer Line, Material Material, float Width, Color Start, Color End)>
            lines = new();

        /// <summary>
        /// The materials of the lines created here.
        /// </summary>
        private readonly List<Material> materials = new();

        /// <summary>
        /// Where the spheres are.
        /// </summary>
        private AuthorPlacement placement;

        /// <summary>
        /// The current places of the spheres; a field only to be reused.
        /// </summary>
        private readonly List<Vector3> positions = new();

        /// <summary>
        /// The rotation of the camera for which <see cref="positions"/> holds.
        /// </summary>
        private Quaternion placedFor;

        /// <summary>
        /// The share of the way between the original places and those of the focus view, for
        /// which the spheres have been moved last.
        /// </summary>
        private float placedShare;

        /// <summary>
        /// The visible spheres with the name and color of their author, those with the most files first.
        /// </summary>
        internal IReadOnlyList<(GameObject Sphere, string Name, Color Color)> Authors => authors;

        /// <summary>
        /// Backing field of <see cref="Authors"/>.
        /// </summary>
        private readonly List<(GameObject Sphere, string Name, Color Color)> authors = new();

        /// <summary>
        /// Colors the city, as it is shown now. To be undone by <see cref="Restore"/>.
        /// </summary>
        /// <param name="city">The city.</param>
        internal void Apply(BranchCity city)
        {
            foreach (GameObject directory in Directories(city, out Dictionary<GameObject, int> levelOf))
            {
                if (directory.TryGetComponent(out Renderer renderer))
                {
                    float share = Mathf.Clamp01(levelOf[directory] / (float)levels);
                    SetColor(renderer, Color.Lerp(groundColor, innermostColor, share));
                }
            }

            Dictionary<string, AuthorSphere> sphereOf = new();
            foreach (AuthorSphere sphere in city.GetComponentsInChildren<AuthorSphere>())
            {
                if (sphere.Author != null)
                {
                    sphereOf[BranchAuthorSelection.Normalized(sphere.Author.ToString())] = sphere;
                }
            }
            Dictionary<Transform, Material> materialOf = new();
            foreach (AuthorColors.Entry author in AuthorColors.Of(city))
            {
                if (!sphereOf.TryGetValue(author.Author, out AuthorSphere sphere))
                {
                    continue;
                }
                SetColor(sphere.GetComponent<Renderer>(), author.Color);
                foreach (Transform child in sphere.transform)
                {
                    if (child.name.StartsWith(labelPrefix) && child.TryGetComponent(out Renderer label))
                    {
                        Hide(label);
                    }
                }
                spheres.Add(new Sphere(sphere.transform));
                authors.Add((sphere.gameObject, sphere.Author.Name, author.Color));
                Material material = MaterialsFactory.New(MaterialsFactory.ShaderType.PortalFreeLine,
                                                         Color.Lerp(groundColor, author.Color, lineStrength));
                materials.Add(material);
                materialOf[sphere.transform] = material;
            }

            foreach (BranchViewEdge edge in city.GetComponentsInChildren<BranchViewEdge>())
            {
                LineRenderer line = edge.Line;
                // A line of an author without an entry stays as it is.
                if (line != null && edge.Sphere != null && materialOf.TryGetValue(edge.Sphere, out Material material))
                {
                    lines.Add((edge, line, line.sharedMaterial, line.startWidth, line.startColor, line.endColor));
                    line.sharedMaterial = material;
                    LineFactory.SetColor(line, Color.white);
                }
            }
        }

        /// <summary>
        /// Decides where the spheres are from now on.
        /// </summary>
        /// <param name="newPlacement">The places for as many spheres as there are <see cref="Authors"/>.</param>
        /// <param name="lineWidth">The width of the lines in world units.</param>
        internal void Arrange(AuthorPlacement newPlacement, float lineWidth)
        {
            placement = newPlacement;
            placedShare = float.NaN;
            foreach ((BranchViewEdge _, LineRenderer line, Material _, float _, Color _, Color _) in lines)
            {
                LineFactory.SetWidth(line, lineWidth);
            }
        }

        /// <summary>
        /// Moves the spheres so that they are behind the city.
        /// </summary>
        /// <param name="rotation">The rotation of the camera around the city.</param>
        /// <param name="share">The share of the way from their original places, from 0 to 1.</param>
        internal void MoveSpheres(Quaternion rotation, float share)
        {
            if (placement == null || rotation == placedFor && share == placedShare)
            {
                return;
            }
            placedFor = rotation;
            placedShare = share;
            placement.Place(rotation, positions);
            for (int i = 0; i < spheres.Count; i++)
            {
                Sphere sphere = spheres[i];
                if (sphere.Transform != null)
                {
                    sphere.Transform.position = Vector3.Lerp(sphere.Position, positions[i], share);
                    sphere.Transform.localScale = Mathf.Lerp(1, placement.Radius / sphere.Radius, share) * sphere.LocalScale;
                }
            }
            // The lines would follow only in the next frame.
            foreach ((BranchViewEdge edge, LineRenderer _, Material _, float _, Color _, Color _) in lines)
            {
                if (edge != null)
                {
                    edge.Follow();
                }
            }
        }

        /// <summary>
        /// Hides the small name SEE shows on hovering over <paramref name="node"/>, in the place of
        /// which there is a readable one.
        /// </summary>
        /// <param name="node">The game node.</param>
        internal void HideHoverLabel(GameObject node)
        {
            foreach (Transform child in node.transform)
            {
                // The tag first: reading the name of every child would allocate memory in every frame.
                if (child.CompareTag(Tags.Text) && child.name.StartsWith(labelPrefix))
                {
                    foreach (Renderer renderer in child.GetComponentsInChildren<Renderer>(true))
                    {
                        Hide(renderer);
                    }
                }
            }
        }

        /// <summary>
        /// Puts everything back as it was before <see cref="Apply"/>. Passes over whatever has been
        /// destroyed meanwhile.
        /// </summary>
        internal void Restore()
        {
            foreach ((BranchViewEdge edge, LineRenderer line, Material material, float width, Color start, Color end) in lines)
            {
                if (line != null)
                {
                    line.sharedMaterial = material;
                    LineFactory.SetWidth(line, width);
                    LineFactory.SetColors(line, start, end);
                }
            }
            foreach (Sphere sphere in spheres)
            {
                if (sphere.Transform != null)
                {
                    sphere.Transform.localPosition = sphere.LocalPosition;
                    sphere.Transform.localScale = sphere.LocalScale;
                }
            }
            foreach ((BranchViewEdge edge, LineRenderer _, Material _, float _, Color _, Color _) in lines)
            {
                if (edge != null)
                {
                    edge.Follow();
                }
            }
            foreach (KeyValuePair<Renderer, MaterialPropertyBlock> block in blocks)
            {
                if (block.Key != null)
                {
                    block.Key.SetPropertyBlock(block.Value);
                }
            }
            foreach (Renderer renderer in hidden)
            {
                if (renderer != null)
                {
                    renderer.forceRenderingOff = false;
                }
            }
            foreach (Material material in materials)
            {
                Destroyer.Destroy(material);
            }
            lines.Clear();
            spheres.Clear();
            authors.Clear();
            blocks.Clear();
            hidden.Clear();
            materials.Clear();
            placement = null;
        }

        /// <summary>
        /// The game nodes containing the files of the branch, and the ground.
        /// </summary>
        /// <param name="city">The city.</param>
        /// <param name="levelOf">How many game nodes contain each of them.</param>
        /// <returns>The game nodes.</returns>
        private static IEnumerable<GameObject> Directories(BranchCity city, out Dictionary<GameObject, int> levelOf)
        {
            HashSet<GameObject> directories = new();
            foreach (Transform child in city.transform)
            {
                if (child.gameObject.IsNode() && child.gameObject.activeInHierarchy)
                {
                    directories.Add(child.gameObject);
                }
            }
            HashSet<GameObject> files = new(city.BranchFileNodes);
            foreach (GameObject file in city.BranchFileNodes)
            {
                Transform ancestor = file == null ? null : file.transform.parent;
                while (ancestor != null && ancestor != city.transform)
                {
                    if (ancestor.gameObject.IsNode())
                    {
                        directories.Add(ancestor.gameObject);
                    }
                    ancestor = ancestor.parent;
                }
            }
            directories.ExceptWith(files);

            levelOf = new Dictionary<GameObject, int>();
            foreach (GameObject directory in directories)
            {
                int level = 0;
                for (Transform ancestor = directory.transform.parent; ancestor != null && ancestor != city.transform;
                     ancestor = ancestor.parent)
                {
                    level += ancestor.gameObject.IsNode() ? 1 : 0;
                }
                levelOf[directory] = level;
            }
            return directories;
        }

        /// <summary>
        /// Shows a renderer in another color.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        /// <param name="color">The color.</param>
        private void SetColor(Renderer renderer, Color color)
        {
            MaterialPropertyBlock original = null;
            MaterialPropertyBlock block = new();
            if (renderer.HasPropertyBlock())
            {
                original = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(original);
                renderer.GetPropertyBlock(block);
            }
            blocks.TryAdd(renderer, original);
            block.SetColor(colorProperty, color);
            renderer.SetPropertyBlock(block);
        }

        /// <summary>
        /// Switches a renderer off if it is not off already.
        /// </summary>
        /// <param name="renderer">The renderer.</param>
        private void Hide(Renderer renderer)
        {
            if (!renderer.forceRenderingOff)
            {
                renderer.forceRenderingOff = true;
                hidden.Add(renderer);
            }
        }
    }
}
