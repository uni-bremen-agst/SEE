using UnityEngine;
using UnityEngine.SceneManagement;

namespace SEE.Game.Avatars
{
    /// <summary>
    /// Binds the FACSvatar dispatcher to the lifetime of the scene containing this component.
    /// </summary>
    public class FACSvatarSceneLifetime : MonoBehaviour
    {
        /// <summary>
        /// The root game object containing the dispatcher and its ZeroMQ listener.
        /// </summary>
        [SerializeField]
        private GameObject dispatcher;

        /// <summary>
        /// Moves the dispatcher back to the owning scene after its Awake method has made it persistent.
        /// Logs an error if the dispatcher is missing, is not a root object, or the owning scene is not loaded.
        /// </summary>
        private void Start()
        {
            Scene owningScene = gameObject.scene;
            if (dispatcher == null || dispatcher.transform.parent != null || !owningScene.isLoaded)
            {
                Debug.LogError("Cannot bind the FACSvatar dispatcher to the owning scene.\n", this);
                return;
            }

            if (dispatcher.scene != owningScene)
            {
                SceneManager.MoveGameObjectToScene(dispatcher, owningScene);
            }
        }
    }
}
