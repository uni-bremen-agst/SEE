using SEE.Controls.Interactables;
using SEE.Utils;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SEE.Game.City.BranchFocus
{
    /// <summary>
    /// Makes everything in the world but one city invisible and unreachable for the mouse,
    /// and undoes this exactly.
    /// </summary>
    /// <remarks>
    /// Nothing is deactivated or moved, so that everything keeps running for the other
    /// players: renderers are only told not to draw, which nothing else in SEE does, world-space
    /// canvases are disabled, and interactable objects are put onto the layer SEE itself
    /// uses for objects that are currently not interactable. Their colliders stay enabled
    /// because SEE reads the sizes of game nodes from them.
    ///
    /// A city has thousands of objects, inactive ones included, and asking Unity for all objects
    /// of a type lists them all each time. That is why the hierarchy is walked through here,
    /// leaving out the city, and little by little.
    ///
    /// Only what was changed here is changed back, and to what it was before.
    /// </remarks>
    internal sealed class SceneIsolation
    {
        /// <summary>
        /// The city that stays visible.
        /// </summary>
        private readonly Transform city;

        /// <summary>
        /// Something else that stays visible with all beneath it; may be null.
        /// </summary>
        private readonly Transform companion;

        /// <summary>
        /// The renderers switched off here.
        /// </summary>
        private readonly HashSet<Renderer> renderers = new();

        /// <summary>
        /// The canvases disabled here.
        /// </summary>
        private readonly HashSet<Canvas> canvases = new();

        /// <summary>
        /// The layers the interactable objects had before they were changed here.
        /// </summary>
        private readonly Dictionary<InteractableObjectBase, int> layers = new();

        /// <summary>
        /// The scene of the objects that survive a change of the scene, which Unity does not list.
        /// </summary>
        private readonly Scene persistentScene;

        /// <summary>
        /// The game objects without a parent, as listed when the current pass has started.
        /// </summary>
        private readonly List<GameObject> roots = new();

        /// <summary>
        /// The game objects without a parent of one scene; a field only to be reused.
        /// </summary>
        private readonly List<GameObject> rootsOfScene = new();

        /// <summary>
        /// The index in <see cref="roots"/> of the one to be visited next.
        /// </summary>
        private int nextRoot;

        /// <summary>
        /// The way from a root to the object visited last: every object on it with the index of
        /// its child to be visited next.
        /// </summary>
        private readonly List<(Transform Parent, int NextChild)> path = new();

        /// <summary>
        /// How many renderers are switched off here.
        /// </summary>
        internal int HiddenRenderers => renderers.Count;

        /// <summary>
        /// Constructor. Does not hide anything yet.
        /// </summary>
        /// <param name="city">The city that stays visible with all beneath it.</param>
        /// <param name="companion">Something else that stays visible; may be null.</param>
        internal SceneIsolation(Transform city, Transform companion)
        {
            this.city = city;
            this.companion = companion;
            GameObject probe = new(nameof(SceneIsolation));
            Object.DontDestroyOnLoad(probe);
            persistentScene = probe.scene;
            Destroyer.Destroy(probe);
        }

        /// <summary>
        /// Goes on with looking for objects to be hidden, for a limited time. The objects of the
        /// room are visited one after the other, over as many calls as needed; then it starts all
        /// over, for objects that have been created meanwhile.
        /// </summary>
        /// <param name="milliseconds">The time after which to stop.</param>
        /// <returns>True if all objects have been visited; the next call starts anew.</returns>
        internal bool Search(double milliseconds = double.PositiveInfinity)
        {
            if (nextRoot == 0)
            {
                ListRoots();
            }
            Stopwatch stopwatch = Stopwatch.StartNew();
            while (VisitNext())
            {
                if (stopwatch.Elapsed.TotalMilliseconds >= milliseconds)
                {
                    return false;
                }
            }
            nextRoot = 0;
            return true;
        }

        /// <summary>
        /// Lists the game objects without a parent of all scenes.
        /// </summary>
        private void ListRoots()
        {
            roots.Clear();
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                AddRoots(SceneManager.GetSceneAt(i));
            }
            AddRoots(persistentScene);
        }

        /// <summary>
        /// Adds the game objects without a parent of <paramref name="scene"/> to <see cref="roots"/>.
        /// </summary>
        /// <param name="scene">The scene.</param>
        private void AddRoots(Scene scene)
        {
            if (scene.isLoaded)
            {
                scene.GetRootGameObjects(rootsOfScene);
                roots.AddRange(rootsOfScene);
            }
        }

        /// <summary>
        /// Visits the next object.
        /// </summary>
        /// <returns>False if there is none left.</returns>
        private bool VisitNext()
        {
            if (path.Count == 0)
            {
                if (nextRoot >= roots.Count)
                {
                    return false;
                }
                GameObject root = roots[nextRoot++];
                // The markers above nodes of the city are created with this flag.
                if (root != null && (root.hideFlags & HideFlags.DontSave) != HideFlags.DontSave)
                {
                    Visit(root.transform);
                }
                return true;
            }
            (Transform parent, int nextChild) = path[^1];
            // The hierarchy may have changed since the last call; what is missed now is visited
            // the next time.
            if (parent == null || nextChild >= parent.childCount)
            {
                path.RemoveAt(path.Count - 1);
                return true;
            }
            path[^1] = (parent, nextChild + 1);
            Visit(parent.GetChild(nextChild));
            return true;
        }

        /// <summary>
        /// Hides an object and has those beneath it visited next. The city, whose objects are
        /// by far the most, is passed over as a whole.
        /// </summary>
        /// <param name="transform">The transform of the object.</param>
        private void Visit(Transform transform)
        {
            if (transform == city || transform == companion)
            {
                return;
            }
            if (transform.TryGetComponent(out Canvas canvas) && !Hide(canvas))
            {
                // A menu or window on the screen; there is nothing of the world in it.
                return;
            }
            if (transform.TryGetComponent(out Renderer renderer) && !renderer.forceRenderingOff)
            {
                renderers.Add(renderer);
                renderer.forceRenderingOff = true;
            }
            if (transform.TryGetComponent(out InteractableObjectBase interactable)
                && transform.gameObject.layer == interactable.InteractableLayer)
            {
                layers.TryAdd(interactable, interactable.InteractableLayer);
                transform.gameObject.layer = interactable.NonInteractableLayer;
            }
            if (transform.childCount > 0)
            {
                path.Add((transform, 0));
            }
        }

        /// <summary>
        /// Disables a canvas if it is in the world rather than on the screen.
        /// </summary>
        /// <param name="canvas">The canvas.</param>
        /// <returns>Whether it is in the world.</returns>
        private bool Hide(Canvas canvas)
        {
            Transform parent = canvas.transform.parent;
            Canvas outer = parent == null ? null : parent.GetComponentInParent<Canvas>(true);
            // A canvas within a disabled one no longer tells that it is in the world.
            bool isInWorld = canvas.renderMode == RenderMode.WorldSpace || outer != null && canvases.Contains(outer);
            if (isInWorld && canvas.enabled)
            {
                canvases.Add(canvas);
                canvas.enabled = false;
            }
            return isInWorld;
        }

        /// <summary>
        /// Undoes all that was changed by <see cref="Search"/>. What has been destroyed
        /// meanwhile is passed over.
        /// </summary>
        internal void Restore()
        {
            foreach (Renderer renderer in renderers)
            {
                if (renderer != null)
                {
                    renderer.forceRenderingOff = false;
                }
            }
            renderers.Clear();

            foreach (Canvas canvas in canvases)
            {
                if (canvas != null)
                {
                    canvas.enabled = true;
                }
            }
            canvases.Clear();

            foreach (KeyValuePair<InteractableObjectBase, int> layer in layers)
            {
                if (layer.Key != null)
                {
                    layer.Key.gameObject.layer = layer.Value;
                }
            }
            layers.Clear();
        }
    }
}
