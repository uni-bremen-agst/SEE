using UnityEngine;
using SEE.Controls.Interactables;
using SEE.Extensions;
using SEE.GraphElementRefs;

namespace SEE.Utils
{
    /// <summary>
    /// Functions to destroy game objects in game or editor mode.
    /// They will also maintain the consistency of <see cref="GraphElementIDMap"/>.
    /// </summary>
    public static class Destroyer
    {
        /// <summary>
        /// Destroys given <paramref name="gameObject"/> using <see cref="UnityEngine.Object.Destroy(Object)"/>
        /// when in play mode (effective only after the current Update loop of Unity) or
        /// <see cref="UnityEngine.Object.DestroyImmediate(Object)"/> when in editor mode
        /// (with immediate effect).
        ///
        /// <b>IMPORTANT:</b> The given <paramref name="gameObject"/> will only be destroyed AFTER the current
        /// frame of Unity is finished. This means that comparing this <paramref name="gameObject"/> to
        /// null in the same frame will still return false until the frame is over.
        /// Use `await UniTask.Yield();` if you want to wait for the destruction to take effect.
        /// Note: You should *not* use UniTask.WaitForEndOfFrame().
        /// WaitForEndOfFrame forces your asynchronous logic to wait for the camera
        /// rendering pipeline to finish. Tying object lifecycle checks to the
        /// render loop can cause unexpected behaviors, especially if you ever run
        /// your game in batch mode (like a dedicated server) or if rendering is skipped/delayed.
        ///
        /// Note: This method will recurse into the children of <paramref name="gameObject"/>
        /// if <paramref name="recurseIntoChildren"/> is true.
        ///
        /// If <paramref name="recurseIntoChildren"/> is false, the orphaned children
        /// of <paramref name="gameObject"/> will have their grandparent as their new parent.
        ///
        /// The <paramref name="gameObject"/> is removed from <see cref="GraphElementIDMap"/>
        /// if it represents a node or edge.
        /// </summary>
        /// <param name="gameObject">Game object to be destroyed (generally, but not necessarily
        /// representing a node or edge).</param>
        /// <param name="recurseIntoChildren">Whether to also destroy the <paramref name="gameObject"/>'s
        /// children.</param>
        public static void Destroy(GameObject gameObject, bool recurseIntoChildren = true)
        {
            if (gameObject != null)
            {
                if (gameObject.IsNode() || gameObject.IsEdge())
                {
                    GraphElementIDMap.Remove(gameObject);
                }
                if (recurseIntoChildren)
                {
                    // We cannot traverse the children and destroy them at the same time.
                    // We first need to collect all children.
                    GameObject[] allChildren = new GameObject[gameObject.transform.childCount];
                    int i = 0;
                    foreach (Transform child in gameObject.transform)
                    {
                        allChildren[i++] = child.gameObject;
                    }

                    // Now we can destroy the children.
                    foreach (GameObject child in allChildren)
                    {
                        Destroy(child, recurseIntoChildren);
                    }
                }
                else
                {
                    // Modifying the transform hierarchy during enumeration can skip children
                    // or behave inconsistently, which can lead to some children not being re-parented
                    // and then being destroyed with the parent. That is why we are copying the
                    // children to a temporary array and then re-parenting from that snapshot.
                    Transform[] children = new Transform[gameObject.transform.childCount];
                    for (int i = 0; i < gameObject.transform.childCount; ++i)
                    {
                        children[i] = gameObject.transform.GetChild(i);
                    }
                    // Orphaned children will have their grandparent as their new parent.
                    foreach (Transform child in children)
                    {
                        child.SetParent(gameObject.transform.parent);
                    }
                }
                /// Make sure that we do not run into an endless recursion. We really
                /// want to call <see cref="Destroy(Object)"></see> and not
                /// <see cref="Destroy(GameObject, bool)"/>.
                Destroy(gameObject as Object);
            }
        }

        /// <summary>
        /// Destroys given <paramref name="object"/> using <see cref="UnityEngine.Object.Destroy(Object)"/>
        /// when in play mode or <see cref="UnityEngine.Object.DestroyImmediate(Object)"/> when in editor mode.
        /// Marks interactable components before destruction so that replacements can register in the same frame.
        /// </summary>
        /// <param name="object">Object to be destroyed.</param>
        public static void Destroy(Object @object)
        {
            if (@object != null)
            {
                if (@object is InteractableObject interactable)
                {
                    interactable.MarkForDestruction();
                }
                else if (@object is GameObject gameObject && gameObject.TryGetComponent(out InteractableObject target))
                {
                    target.MarkForDestruction();
                }

                // We must use DestroyImmediate when we are in the editor mode.
                if (Application.isPlaying)
                {
                    // playing either in a built player or in the player of the editor
                    Object.Destroy(@object);
                }
                else
                {
                    // game is not played; we are in the editor mode
                    Object.DestroyImmediate(@object);
                }
            }
        }

        /// <summary>
        /// If <paramref name="gameObject"/> has a component of type <typeparamref name="T"/>,
        /// this component will be destroyed. If there is no such component, nothing happens.
        /// </summary>
        /// <typeparam name="T">type of component to be destroyed</typeparam>
        /// <param name="gameObject">Game object whose component is to be destroyed.</param>
        public static void Destroy<T>(this GameObject gameObject) where T : Component
        {
            if (gameObject.TryGetComponent(out T component))
            {
                Destroy(component);
            }
        }
    }
}
