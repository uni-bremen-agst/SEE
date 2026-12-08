using Dissonance;
using SEE.Game.Avatars;
using SEE.Extensions;
using SEE.UserSettings;
using Sirenix.OdinInspector;
using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace SEE.Game.Worlds
{
    /// <summary>
    /// Spawns players in multi-player mode.
    /// </summary>
    public class PlayerSpawner : NetworkBehaviour
    {
        /// <summary>
        /// Information needed to spawn a player avatar.
        /// </summary>
        [Serializable]
        private class SpawnInfo
        {
            /// <summary>
            /// Avatar game object used as prefab.
            /// </summary>
            [Tooltip("Avatar game object used as prefab.")]
            public GameObject PlayerPrefab;

            /// <summary>
            /// World-space position at which to spawn a player.
            /// </summary>
            [Tooltip("World-space position at which to spawn the avatar.")]
            public Vector3 Position;

            /// <summary>
            /// Rotation of the avatar in degrees along the y axis when the avatar is spawned.
            /// </summary>
            [Tooltip("Rotation in degrees along the y axis.")]
            public float Rotation;

            /// <summary>
            /// The folder where the player prefabs are located.
            /// </summary>
            private const string playerPrefabFolder = "Prefabs/Players/CC4";

            /// <summary>
            /// Constructor to create a spawn-information object.
            /// </summary>
            /// <param name="prefabName">Name of the prefab file for the avatar; must be located in <see cref="playerPrefabFolder"/>.</param>
            /// <param name="position">World-space position at which to spawn a player.</param>
            /// <param name="rotation">Rotation of the avatar in degrees along the y axis when the avatar is spawned.</param>
            /// <exception cref="Exception">Thrown in case the <paramref name="prefabName"/> cannot be loaded.</exception>
            public SpawnInfo(string prefabName, Vector3 position, int rotation)
            {
                PlayerPrefab = Resources.Load<GameObject>(Path(prefabName));
                if (PlayerPrefab == null)
                {
                    throw new Exception($"Player prefab {Path(prefabName)} not found.\n");
                }

                Position = position;
                Rotation = rotation;

                return;

                static string Path(string prefabName) => $"{playerPrefabFolder}/{prefabName}";
            }
        }

        /// <summary>
        /// The dissonance communication. Its game object holds the remote players as its children.
        /// </summary>
        private DissonanceComms dissonanceComms = null;

        /// <summary>
        /// The network manager on which the server-side connection callbacks are registered.
        /// </summary>
        private NetworkManager registeredNetworkManager;

        /// <summary>
        /// The information needed to spawn player avatars.
        /// </summary>
        /// <remarks>This field must not be readonly. It will be changed by Odin during serialization.</remarks>
        [Tooltip("The information to be used to spawn players."), ShowInInspector, SerializeField]
        private List<SpawnInfo> playerSpawns;

        /// <summary>
        /// The name of the player prefabs used for spawning. These prefabs must be located in the
        /// <see cref="SpawnInfo.playerPrefabFolder"/>.
        /// </summary>
        /// <remarks>Order by male and female and then by name.</remarks>
        public static List<string> Prefabs = new()
        {
            // Males
           "Caleb",
           "Carlos",
           "Dwayne",
           "Eddy",
           "Hayashi",
           "Karl",
           "Kevin",
           "Tao",
           "Yvo",
           // Females
           "Hanna",
           "Luise",
           "Paula",
           "Petra",
           "Shi",
           "Susan",
        };

        /// <summary>
        /// Initializes the player spawns if they are not already set by the user in the Unity inspector.
        /// </summary>
        private void Awake()
        {
            if (playerSpawns == null || playerSpawns.Count == 0)
            {
                // TODO (#832): This should be computed.
                playerSpawns = new()
                {
                    new SpawnInfo(Prefabs[0], new Vector3(0.4f, 0f, -5.8f), 270),
                    new SpawnInfo(Prefabs[1], new Vector3(0.4f, 0f, -6.6f), 270),
                    new SpawnInfo(Prefabs[2], new Vector3(0.4f, 0f, -7.8f), 270),
                    new SpawnInfo(Prefabs[3], new Vector3(-3.5f, 0f, -5.8f), 90),
                    new SpawnInfo(Prefabs[4], new Vector3(-3.5f, 0f, -6.8f), 90),
                    new SpawnInfo(Prefabs[5], new Vector3(-3.5f, 0f, -7.8f), 90),
                    new SpawnInfo(Prefabs[6], new Vector3(-3.5f, 0f, -7.8f), 90),
                    new SpawnInfo(Prefabs[7], new Vector3(-3.5f, 0f, -7.8f), 90),
                    new SpawnInfo(Prefabs[8], new Vector3(-3.5f, 0f, -7.8f), 90),
                    new SpawnInfo(Prefabs[9], new Vector3(-3.5f, 0f, -7.8f), 90),
                    new SpawnInfo(Prefabs[10], new Vector3(-3.5f, 0f, -7.8f), 90),
                    new SpawnInfo(Prefabs[11], new Vector3(-3.5f, 0f, -7.8f), 90),
                    new SpawnInfo(Prefabs[12], new Vector3(-3.5f, 0f, -7.8f), 90),
                    new SpawnInfo(Prefabs[13], new Vector3(-3.5f, 0f, -7.8f), 90),
                    new SpawnInfo(Prefabs[13], new Vector3(-3.5f, 0f, -7.8f), 90),
                };
            }
        }

        /// <summary>
        /// Initializes the local Dissonance player name before voice communication starts.
        /// </summary>
        /// <exception cref="Exception">Thrown if the network configuration is missing.</exception>
        private void OnEnable()
        {
            if (UserSetting.Instance.Network == null)
            {
                throw new Exception("Network configuration not found.\n");
            }

            if (dissonanceComms == null)
            {
                dissonanceComms = FindFirstObjectByType<DissonanceComms>();
                // The local player name must be set before Dissonance starts.
                dissonanceComms.LocalPlayerName = UserSetting.Instance.Player.PlayerName;
            }
        }

        /// <summary>
        /// Registers server-side connection callbacks when the spawner is spawned.
        /// </summary>
        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsServer)
            {
                registeredNetworkManager = NetworkManager;
                registeredNetworkManager.OnClientConnectedCallback += ClientConnects;
                registeredNetworkManager.OnClientDisconnectCallback += ClientDisconnects;
            }
        }

        /// <summary>
        /// Spawns the host's local player after all in-scene network objects have been spawned.
        /// </summary>
        protected override void OnInSceneObjectsSpawned()
        {
            base.OnInSceneObjectsSpawned();
            if (IsHost)
            {
                SpawnPlayer();
            }
        }

        /// <summary>
        /// Requests the local player for a pure client after initial network session synchronization.
        /// </summary>
        protected override void OnNetworkSessionSynchronized()
        {
            base.OnNetworkSessionSynchronized();
            if (IsClient && !IsServer)
            {
                SpawnPlayer();
            }
        }

        /// <summary>
        /// Unregisters the server-side connection callbacks when the spawner is despawned.
        /// </summary>
        public override void OnNetworkDespawn()
        {
            UnregisterNetworkCallbacks();
            base.OnNetworkDespawn();
        }

        /// <summary>
        /// Releases any remaining connection callbacks when the spawner is destroyed.
        /// </summary>
        public override void OnDestroy()
        {
            UnregisterNetworkCallbacks();
            base.OnDestroy();
        }

        /// <summary>
        /// Unregisters the connection callbacks from the network manager that registered them.
        /// </summary>
        private void UnregisterNetworkCallbacks()
        {
            if (registeredNetworkManager != null)
            {
                registeredNetworkManager.OnClientConnectedCallback -= ClientConnects;
                registeredNetworkManager.OnClientDisconnectCallback -= ClientDisconnects;
            }
            registeredNetworkManager = null;
        }

        /// <summary>
        /// RPC method to spawn a player on the server.
        /// </summary>
        /// <param name="clientId">The network ID of the client who is requesting to spawn a local player.</param>
        /// <param name="avatarIndex">The index of the avatar to spawn.</param>
        /// <remarks>This method is called by clients, but executed on the server.</remarks>
        [Rpc(SendTo.Server)]
        private void SpawnOnServerRpc(ulong clientId, string playerName, uint avatarIndex)
        {
            Spawn(clientId, playerName, avatarIndex);
        }

        /// <summary>
        /// Spawns the local host player or requests the local player from the server after synchronization.
        /// Does nothing if a local player already exists or the network is shutting down.
        /// </summary>
        private void SpawnPlayer()
        {
            NetworkManager networkManager = this.NetworkManager;
            if (!IsSpawned || !IsClient || networkManager == null || !networkManager.IsListening
                || networkManager.ShutdownInProgress || networkManager.LocalClient.PlayerObject != null)
            {
                return;
            }

            ulong clientId = networkManager.LocalClientId;
            string playerName = UserSetting.Instance.Player.PlayerName;
            uint avatarIndex = UserSetting.Instance.Player.AvatarIndex;

            // Spawn the local player. This code is executed by a host only.
            // Pure servers (i.e., those that are not hosts) must not spawn a local player.
            if (IsHost)
            {
                Spawn(clientId, playerName, avatarIndex);
            }
            else
            {
                // A pure client requests its player from the server after network session synchronization.
                // Only the server is allowed to spawn the player network object.
                Log($"Player with client {clientId} is connected with server (client side).\n");
                SpawnOnServerRpc(clientId, playerName, avatarIndex);
            }
        }

        /// <summary>
        /// Logs given <paramref name="message"/> to the console.
        /// </summary>
        /// <param name="message">Message to be logged.</param>
        [System.Diagnostics.Conditional("DEBUG")]
        private static void Log(string message)
        {
            Debug.Log($"[{nameof(PlayerSpawner)}] {message}\n");
        }

        /// <summary>
        /// Reports that a client with given <paramref name="clientId"/> has connected.
        /// </summary>
        /// <param name="clientId">The network ID of the connecting client.</param>
        /// <remarks>This code is executed only on the server.</remarks>
        /// <remarks>Do not confuse client IDs with <see cref="NetworkBehaviour.NetworkObjectId"/>.</remarks>
        private void ClientConnects(ulong clientId)
        {
            Log($"Player with client id {clientId} connects with server (server side).\n");
        }

        /// <summary>
        /// Reports that a client with given <paramref name="clientId"/> has disconnected.
        /// </summary>
        /// <param name="clientId">The network ID of the disconnecting client.</param>
        /// <remarks>This code is executed only on the server.</remarks>
        /// <remarks>Do not confuse client IDs with <see cref="NetworkBehaviour.NetworkObjectId"/>.</remarks>
        private static void ClientDisconnects(ulong clientId)
        {
            Log($"Player with ID {clientId} disconnects.\n");
        }

        /// <summary>
        /// Spawns a player for the client with given <paramref name="clientId"/>.
        /// </summary>
        /// <param name="clientId">The network ID of the client for which to spawn a player.</param>
        /// <param name="nameOfPlayer">The name of the player to be spawn.</param>
        /// <param name="avatarIndex">The index of the avatar to be spawned relative to <see cref="playerSpawns"/>.</param>
        /// <remarks>This code is executed on a server. Only servers are allowed to spawn players.</remarks>
        private void Spawn(ulong clientId, string nameOfPlayer, uint avatarIndex)
        {
            Log($"Player with client {clientId} named {nameOfPlayer} requests to spawn an avatar with index {avatarIndex}.\n");

            // Make sure the index is within the bounds of the playerSpawns list.
            int index = (int)avatarIndex % playerSpawns.Count;
            GameObject player = Instantiate(playerSpawns[index].PlayerPrefab,
                                            playerSpawns[index].Position,
                                            Quaternion.Euler(new Vector3(0, playerSpawns[index].Rotation, 0)));
            player.name = nameOfPlayer;

            Log($"Spawned {player.name} for client {clientId}.\n");

            if (player.TryGetComponentOrLog(out NetworkObject net))
            {
                // By default a newly spawned network Prefab instance is owned by the server
                // unless otherwise specified. However, in case of SpawnAsPlayerObject, if
                // the player already had a prefab instance assigned, then the client owns
                // the NetworkObject of that prefab instance unless there's additional
                // server-side specific user code that removes or changes the ownership.
                // Note: The following method can only be called by a server.
                net.SpawnAsPlayerObject(clientId, destroyWithScene: true);

                PlayerNameMap.AddOrUpdatePlayerName(net.NetworkObjectId, nameOfPlayer);

                // A network Prefab is any unity Prefab asset that has one NetworkObject
                // component attached to a GameObject within the prefab.
                // player is a network Prefab, i.e., it has a NetworkObject attached to it.
                // More commonly, the NetworkObject component is attached to the root GameObject
                // of the Prefab asset because this allows any child GameObject to have
                // NetworkBehaviour components automatically assigned to the NetworkObject.
                // The reason for this is that a NetworkObject component attached to a
                // GameObject will be assigned (associated with) any NetworkBehaviour components on:
                //
                // (1) the same GameObject that the NetworkObject component is attached to
                // (2) any child or children of the GameObject that the NetworkObject is attached to.
                //
                // A caveat of the above two rules is when one of the children GameObjects also
                // has a NetworkObject component assigned to it (a.k.a. "Nested NetworkObjects").
                // Nested NetworkObject components aren't permitted in network prefabs.
            }
            // Sets the name of the player on the server side. Instances of the player prefab
            // instantiated on other clients will request their name when they are spawned
            // (see PlayerName.Start()).
            PlayerName.SetPlayerName(player, nameOfPlayer);
        }
    }
}
