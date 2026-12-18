using Cysharp.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using SEE.Cities;
using SEE.Controls.Interactables;
using SEE.Extensions;
using SEE.Game;
using SEE.Game.City;
using SEE.Game.Drawable;
using SEE.Net.Actions;
using SEE.Net.Actions.City;
using SEE.Net.Actions.Table;
using SEE.Net.Util;
using SEE.UserSettings;
using SEE.Utils;

namespace SEE.Net
{
    /// <summary>
    /// Gateway to the server.
    /// </summary>
    public class ActionNetwork : NetworkBehaviour
    {
        /// <summary>
        /// The server id to verify sender for client RPCs.
        /// </summary>
        public static ulong ServerClientId = NetworkManager.ServerClientId;

        /// Collect and preserve the fragments of packages.
        public Dictionary<string, List<Fragment>> fragmentsGatherer = new();

        /// <summary>
        /// Cancels asynchronous synchronization tasks when this network session ends.
        /// </summary>
        private CancellationTokenSource sessionCancellation;

        /// <summary>
        /// Tracks clients being synchronized and whether a creation response is pending for each client.
        /// </summary>
        private readonly Dictionary<ulong, bool> synchronizingClients = new();

        /// <summary>
        /// Whether the a client has fetched the code cities from the server
        /// or a server has initialized
        /// </summary>
        private bool networkIsSetUp = false;

        private void Start()
        {
            FetchCities();
        }

        /// <summary>
        /// Registers this instance for network communication and fetches the multiplayer city files
        /// from the backend on the server or host.
        /// Creates a cancellation source for the new network session.
        /// </summary>
        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            sessionCancellation = new CancellationTokenSource();
            Network.ActionNetworkInst = this;
            FetchCities();
        }

        /// <summary>
        /// Cancels synchronization tasks, unregisters this instance and clears its session state.
        /// Clears action history and server-side interaction registrations and stops file monitoring
        /// only if this is the registered action network.
        /// </summary>
        public override void OnNetworkDespawn()
        {
            CancellationTokenSource cancellation = sessionCancellation;
            sessionCancellation = null;
            cancellation?.Cancel();
            cancellation?.Dispose();

            if (ReferenceEquals(Network.ActionNetworkInst, this))
            {
                Network.ActionNetworkInst = null;
                FileWatcher.StopWatching();
                Network.NetworkActionList.Clear();
                SetGrabNetAction.GrabbedObjects.Clear();
                SetHoverNetAction.HoveredObjects.Clear();
                SetSelectNetAction.SelectedObjects.Clear();
            }
            fragmentsGatherer.Clear();
            synchronizingClients.Clear();
            networkIsSetUp = false;
            base.OnNetworkDespawn();
        }

        /// <summary>
        /// Fetches the multiplayer city files from the backend on the server or host.
        /// Requests synchronization on clients and binds initialization to the current network session.
        /// </summary>
        private void FetchCities()
        {
            if (!networkIsSetUp && IsSpawned && sessionCancellation != null)
            {
                if (IsServer || IsHost)
                {
                    // We are a server.
                    Debug.Log("Starting server action network!\n");
                    BackendSyncUtil.InitializeCitiesAsync(sessionCancellation.Token).Forget();
                    networkIsSetUp = true;
                }
                if (IsClient)
                {
                    // We are a client.
                    Debug.Log("Starting client action network!\n");
                    RequestSynchronizationServerRpc();
                    networkIsSetUp = true;
                }
            }
        }

        /// <summary>
        /// Sends an action to all clients in the recipients list, or to all connected clients
        /// (except the sender) if recipients is null.
        /// </summary>
        /// <param name="serializedAction">The serialized action to be broadcasted.</param>
        /// <param name="recipientIds">The list of recipients of the action; if null, all
        /// connected clients will be notified.</param>
        /// <param name="rpcParams">The additional RPC parameters.</param>
        [Rpc(SendTo.Server)]
        public void BroadcastActionServerRpc(string serializedAction, ulong[] recipientIds = null, RpcParams rpcParams = default)
        {
            if (!IsServer && !IsHost)
            {
                return;
            }
            if (recipientIds != null && recipientIds.Length == 0)
            {
                return;
            }

            ulong sender = rpcParams.Receive.SenderClientId;
            AbstractNetAction deserializedAction = ActionSerializer.Deserialize(serializedAction);
            ServerCompletion completion = CompleteOnServer(deserializedAction, sender, ref serializedAction);
            if (completion == ServerCompletion.Rejected)
            {
                return;
            }
            if (deserializedAction.ShouldBeSentToNewClient)
            {
                Network.NetworkActionList.Add(serializedAction);
            }
            deserializedAction.ExecuteOnServer();

            if (completion == ServerCompletion.Changed)
            {
                // The changed action may need a different number of fragments.
                ForwardToClients(serializedAction, sender, recipientIds);
            }
            else if (recipientIds == null)
            {
                ulong senderId = rpcParams.Receive.SenderClientId;
                ExecuteActionClientRpc(serializedAction, RpcTarget.Not(senderId, RpcTargetUse.Temp));
            }
            else
            {
                using NativeArray<ulong> targetClientIds = new(recipientIds, Allocator.Temp);
                ExecuteActionClientRpc(serializedAction, RpcTarget.Group(targetClientIds, RpcTargetUse.Temp));
            }
        }

        /// <summary>
        /// Lets <paramref name="action"/> complete itself with what only the server knows
        /// (see <see cref="AbstractNetAction.CompleteOnServer(ulong)"/>). If it was changed,
        /// <paramref name="serializedAction"/> is replaced by its new serialization.
        /// </summary>
        /// <param name="action">The deserialized action.</param>
        /// <param name="sender">The ID of the client that actually sent the action.</param>
        /// <param name="serializedAction">The action as it was received; afterwards, as
        /// it must be stored and relayed.</param>
        /// <returns>The result of <see cref="AbstractNetAction.CompleteOnServer(ulong)"/>.</returns>
        private static ServerCompletion CompleteOnServer(AbstractNetAction action, ulong sender, ref string serializedAction)
        {
            // TODO(#1094): Check action.Requester against sender here for every action,
            // not only for those overriding CompleteOnServer (e.g., TranscriptNetAction).
            ServerCompletion completion = action.CompleteOnServer(sender);
            switch (completion)
            {
                case ServerCompletion.Changed:
                    serializedAction = ActionSerializer.Serialize(action);
                    break;
                case ServerCompletion.Rejected:
                    Debug.LogWarning($"An action {action.GetType().Name} of client {sender} was rejected.\n");
                    break;
            }
            return completion;
        }

        /// <summary>
        /// Sends <paramref name="serializedAction"/> to the clients in <paramref name="recipientIds"/>,
        /// or to all clients except <paramref name="sender"/> if <paramref name="recipientIds"/> is null.
        /// The action is split into fragments if it is too long for one message.
        /// </summary>
        /// <param name="serializedAction">The serialized action to be sent.</param>
        /// <param name="sender">The ID of the client that sent the action.</param>
        /// <param name="recipientIds">The recipients; null for all clients except <paramref name="sender"/>.</param>
        private void ForwardToClients(string serializedAction, ulong sender, ulong[] recipientIds)
        {
            NativeArray<ulong> targetClientIds = recipientIds == null
                ? default
                : new NativeArray<ulong>(recipientIds, Allocator.Temp);
            try
            {
                if (serializedAction.Length < Network.MaxPacketSize)
                {
                    ExecuteActionClientRpc(serializedAction, Targets());
                }
                else
                {
                    List<string> fragments = Network.SplitString(serializedAction, Network.MaxPacketSize);
                    string id = System.Guid.NewGuid().ToString();
                    for (int i = 0; i < fragments.Count; i++)
                    {
                        ReceiveFragmentActionClientRpc(id, fragments.Count, i, fragments[i], Targets());
                    }
                }
            }
            finally
            {
                if (targetClientIds.IsCreated)
                {
                    targetClientIds.Dispose();
                }
            }

            BaseRpcTarget Targets()
            {
                return recipientIds == null
                    ? RpcTarget.Not(sender, RpcTargetUse.Temp)
                    : RpcTarget.Group(targetClientIds, RpcTargetUse.Temp);
            }
        }

        /// <summary>
        /// Receives the fragments of a packet and performs the broadcast when all fragments of the packet are present.
        /// </summary>
        /// <param name="id">The packet id.</param>
        /// <param name="packetSize">The size of fragments of the packet.</param>
        /// <param name="currentFragment">The current fragment.</param>
        /// <param name="data">The data of the fragment.</param>
        /// <param name="recipients">The recipients of the call.</param>
        /// <param name="rpcParams">Used to identify the sender.</param>
        [Rpc(SendTo.Server)]
        public void BroadcastActionServerRpc(string id, int packetSize, int currentFragment, string data, ulong[] recipients, RpcParams rpcParams = default)
        {
            Fragment fragment = new(id, packetSize, currentFragment, data);
            if (fragmentsGatherer.TryGetValue(fragment.PacketID, out List<Fragment> fragments))
            {
                fragments.Add(fragment);
            }
            else
            {
                List<Fragment> frags = new() { fragment };
                fragmentsGatherer.Add(fragment.PacketID, frags);
            }
            if (fragmentsGatherer.TryGetValue(fragment.PacketID, out List<Fragment> f)
                && Fragment.CombineFragments(f) != "")
            {
                BroadcastFragmentedAction(fragment.PacketID, recipients, rpcParams.Receive.SenderClientId);
            }
        }

        /// <summary>
        /// Performs the broadcast. First, the serialized string is assembled.
        /// </summary>
        /// <param name="key">The packet id.</param>
        /// <param name="recipientIds">The recipients of the call.</param>
        /// <param name="sender">The ID of the client that sent the fragments.</param>
        /// <remarks>This is not an RPC: if the server called an RPC on itself, the
        /// server, not the client, would appear as the sender.</remarks>
        private void BroadcastFragmentedAction(string key, ulong[] recipientIds, ulong sender)
        {
            if (!IsServer && !IsHost)
            {
                return;
            }
            if (recipientIds != null && recipientIds.Length == 0)
            {
                return;
            }
            if (fragmentsGatherer.TryGetValue(key, out List<Fragment> fragments))
            {
                string serializedAction = Fragment.CombineFragments(fragments);
                AbstractNetAction deserializedAction = ActionSerializer.Deserialize(serializedAction);
                ServerCompletion completion = CompleteOnServer(deserializedAction, sender, ref serializedAction);
                if (completion == ServerCompletion.Rejected)
                {
                    fragmentsGatherer.Remove(key);
                    return;
                }
                if (deserializedAction.ShouldBeSentToNewClient)
                {
                    Network.NetworkActionList.Add(serializedAction);
                }
                deserializedAction.ExecuteOnServer();

                if (completion == ServerCompletion.Changed)
                {
                    // The changed action may need a different number of fragments.
                    ForwardToClients(serializedAction, sender, recipientIds);
                }
                else if (recipientIds == null)
                {
                    ulong senderId = sender;
                    foreach (Fragment fragment in fragments)
                    {
                        ReceiveFragmentActionClientRpc(fragment.PacketID, fragment.PacketSize,
                            fragment.CurrentFragment, fragment.Data, RpcTarget.Not(senderId, RpcTargetUse.Temp));
                    }
                }
                else
                {
                    using NativeArray<ulong> targetClientIds = new(recipientIds, Allocator.Temp);
                    foreach (Fragment fragment in fragments)
                    {
                        ReceiveFragmentActionClientRpc(fragment.PacketID, fragment.PacketSize,
                            fragment.CurrentFragment, fragment.Data, RpcTarget.Group(targetClientIds, RpcTargetUse.Temp));
                    }
                }
                fragmentsGatherer.Remove(key);
            }
        }

        /// <summary>
        /// Requests client synchronization.
        /// This RPC is called by the client to initiate the synchronization process.
        /// </summary>
        /// <param name="rpcParams">The additional RPC parameters.</param>
        [Rpc(SendTo.Server)]
        public void RequestSynchronizationServerRpc(RpcParams rpcParams = default)
        {
            if (!IsServer && !IsHost)
            {
                return;
            }

            ulong senderId = rpcParams.Receive.SenderClientId;
            SyncFilesClientRpc(Network.ServerId, UserSetting.Instance.Network.BackendServerAPI, UserSetting.Instance.Video.LiveKitUrl, UserSetting.Instance.Video.RoomName, RpcTarget.Single(senderId, RpcTargetUse.Temp));
        }

        /// <summary>
        /// Determines whether the original network session is still active and not shutting down.
        /// </summary>
        /// <param name="cancellationToken">The token of the original network session.</param>
        /// <returns>True if the session can still send network messages; otherwise, false.</returns>
        private bool IsSessionActive(CancellationToken cancellationToken)
        {
            return !cancellationToken.IsCancellationRequested && this != null && IsSpawned
                && ReferenceEquals(Network.ActionNetworkInst, this) && NetworkManager != null
                && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress;
        }

        /// <summary>
        /// Determines whether the server can continue synchronizing the specified client.
        /// </summary>
        /// <param name="clientId">The ID of the receiving client.</param>
        /// <param name="cancellationToken">The token of the original network session.</param>
        /// <returns>True if the session is active and the client is still connected; otherwise, false.</returns>
        private bool CanSynchronizeClient(ulong clientId, CancellationToken cancellationToken)
        {
            return IsSessionActive(cancellationToken) && IsServer
                && NetworkManager.ConnectedClients.ContainsKey(clientId);
        }

        /// <summary>
        /// Releases the grabs of a disconnected client and informs the remaining clients.
        /// Does not release objects that are still registered as grabbed by another client.
        /// No actions are sent once the network session is shutting down.
        /// </summary>
        /// <param name="clientId">The network ID of the disconnected client.</param>
        internal void ReleaseClientGrabs(ulong clientId)
        {
            if (!IsServer || sessionCancellation == null || !IsSessionActive(sessionCancellation.Token))
            {
                return;
            }

            if (!SetGrabNetAction.GrabbedObjects.TryGetValue(clientId, out HashSet<InteractableObject> grabbed))
            {
                return;
            }

            SetGrabNetAction.GrabbedObjects.Remove(clientId);
            foreach (InteractableObject interactable in grabbed)
            {
                if (interactable == null || !ReferenceEquals(InteractableObject.Get(interactable.name), interactable)
                    || SetGrabNetAction.GrabbedObjects.Values.Any(objects => objects.Contains(interactable)))
                {
                    continue;
                }

                SetGrabNetAction release = new(interactable, false) { Requester = ServerClientId };
                ForwardToClients(ActionSerializer.Serialize(release), ServerClientId, null);

                // Client RPCs are not executed on the host. Release its local state explicitly.
                if (IsHost && interactable.IsGrabbed)
                {
                    interactable.SetGrab(false, false);
                }
            }
        }

        /// <summary>
        /// Releases the hovers of a disconnected client and informs the remaining clients.
        /// Preserves objects still registered as hovered by another client.
        /// No actions are sent once the network session is shutting down.
        /// </summary>
        /// <param name="clientId">The network ID of the disconnected client.</param>
        internal void ReleaseClientHovers(ulong clientId)
        {
            if (!IsServer || sessionCancellation == null || !IsSessionActive(sessionCancellation.Token))
            {
                return;
            }

            if (!SetHoverNetAction.HoveredObjects.TryGetValue(clientId, out HashSet<InteractableObject> hovered))
            {
                return;
            }

            SetHoverNetAction.HoveredObjects.Remove(clientId);
            foreach (InteractableObject interactable in hovered)
            {
                if (interactable == null || !ReferenceEquals(InteractableObject.Get(interactable.name), interactable)
                    || SetHoverNetAction.HoveredObjects.Values.Any(objects => objects.Contains(interactable)))
                {
                    continue;
                }

                SetHoverNetAction release = new(interactable, 0) { Requester = ServerClientId };
                ForwardToClients(ActionSerializer.Serialize(release), ServerClientId, null);

                // Client RPCs are not executed on the host. Release its local state explicitly.
                if (IsHost && interactable.IsHovered)
                {
                    interactable.SetHoverFlags(0, false);
                }
            }
        }

        /// <summary>
        /// Releases the selections of a disconnected client and informs the remaining clients.
        /// Preserves objects still registered as selected by another client.
        /// Records each released selection for subsequent synchronization of new clients.
        /// No actions are sent once the network session is shutting down.
        /// </summary>
        /// <param name="clientId">The network ID of the disconnected client.</param>
        internal void ReleaseClientSelections(ulong clientId)
        {
            if (!IsServer || sessionCancellation == null || !IsSessionActive(sessionCancellation.Token))
            {
                return;
            }

            if (!SetSelectNetAction.SelectedObjects.TryGetValue(clientId, out HashSet<InteractableObject> selected))
            {
                return;
            }

            SetSelectNetAction.SelectedObjects.Remove(clientId);
            foreach (InteractableObject interactable in selected)
            {
                if (interactable == null || !ReferenceEquals(InteractableObject.Get(interactable.name), interactable)
                    || SetSelectNetAction.SelectedObjects.Values.Any(objects => objects.Contains(interactable)))
                {
                    continue;
                }

                SetSelectNetAction release = new(interactable, false) { Requester = ServerClientId };
                string serializedRelease = ActionSerializer.Serialize(release);
                Network.NetworkActionList.Add(serializedRelease);
                ForwardToClients(serializedRelease, ServerClientId, null);

                // Client RPCs are not executed on the host. Release its local state explicitly.
                if (IsHost && interactable.IsSelected)
                {
                    interactable.SetSelect(false, false);
                }
            }
        }

        /// <summary>
        /// Syncs the current state of the server with the connecting client.
        /// Ignores repeated requests while synchronization of the same client is in progress.
        /// </summary>
        /// <param name="clientId">The ID of the receiving client.</param>
        /// <param name="rpcParams">The additional RPC parameters identifying the requesting client.</param>
        [Rpc(SendTo.Server)]
        internal void SyncClientServerRpc(ulong clientId, RpcParams rpcParams = default)
        {
            if (sessionCancellation == null || clientId != rpcParams.Receive.SenderClientId)
            {
                return;
            }

            CancellationToken cancellationToken = sessionCancellation.Token;
            if (!CanSynchronizeClient(clientId, cancellationToken) || synchronizingClients.ContainsKey(clientId))
            {
                return;
            }

            synchronizingClients.Add(clientId, false);
            SyncActionsAsync(clientId, cancellationToken).Forget();
        }

        /// <summary>
        /// Replays the stored actions and synchronizes the drawables for the specified client.
        /// Stops when the client disconnects or the network session ends.
        /// </summary>
        /// <param name="clientId">The ID of the receiving client.</param>
        /// <param name="cancellationToken">The token of the original network session.</param>
        /// <returns>A task that completes when synchronization finishes or is abandoned.</returns>
        private async UniTask SyncActionsAsync(ulong clientId, CancellationToken cancellationToken)
        {
            try
            {
                foreach (string serializedAction in Network.NetworkActionList.ToList())
                {
                    if (!CanSynchronizeClient(clientId, cancellationToken))
                    {
                        return;
                    }

                    AbstractNetAction action = ActionSerializer.Deserialize(serializedAction);
                    if (action is AddCityNetAction || action is SpawnTableNetAction)
                    {
                        synchronizingClients[clientId] = true;
                        ExecuteCityOrTableCreationUnsafeWithResponseClientRpc(
                            serializedAction, RpcTarget.Single(clientId, RpcTargetUse.Temp));
                        await UniTask.WaitUntil(
                            () => !CanSynchronizeClient(clientId, cancellationToken) || !synchronizingClients[clientId],
                            cancellationToken: cancellationToken);
                    }
                    else
                    {
                        ExecuteActionUnsafeClientRpc(serializedAction, RpcTarget.Single(clientId, RpcTargetUse.Temp));
                    }
                }

                if (CanSynchronizeClient(clientId, cancellationToken))
                {
                    DrawableSynchronizer.Synchronize(clientId);
                }
            }
            catch (System.OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The network session ended before synchronization completed.
            }
            finally
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    synchronizingClients.Remove(clientId);
                }
            }
        }

        /// <summary>
        /// Releases the synchronization lock for the client that completed a creation action.
        /// Ignores responses from clients that are not waiting for synchronization.
        /// </summary>
        /// <param name="rpcParams">The additional RPC parameters identifying the responding client.</param>
        [Rpc(SendTo.Server)]
        private void ClientResponseActionExecutionToServerRpc(RpcParams rpcParams = default)
        {
            if (!IsServer)
            {
                return;
            }

            ulong clientId = rpcParams.Receive.SenderClientId;
            if (synchronizingClients.TryGetValue(clientId, out bool waitingForResponse) && waitingForResponse)
            {
                synchronizingClients[clientId] = false;
            }
        }

        /// <summary>
        /// Determines whether the unsafe action execution should be skipped.
        /// This is the case if the executor is the host or server,
        /// or if the sender is not the server.
        /// </summary>
        /// <param name="rpcParams">The RPC parameters.</param>
        /// <returns>True if the execution should be skipped; otherwise, false.</returns>
        private bool ShouldSkipUnsafeRpcExecution(RpcParams rpcParams)
        {
            if (IsHost || IsServer)
            {
                return true;
            }

            if (rpcParams.Receive.SenderClientId != ServerClientId)
            {
                Debug.LogWarning($"Received an ExecuteActionUnsafeClientRpc from client ID {rpcParams.Receive.SenderClientId}!\n");
                return true;
            }

            return false;
        }

        /// <summary>
        /// Performs an unsafe creation of either a code city or table
        /// on the client side and then sends a response to the server.
        /// The response is only sent while the original network session is still active.
        /// </summary>
        /// <param name="serializedAction">The serialized action to be broadcasted.</param>
        /// <param name="rpcParams">The additional RPC parameters.</param>
        /// <exception cref="System.Exception">Thrown if the action is neither an <see cref="AddCityNetAction"/>
        /// nor a <see cref="SpawnTableNetAction"/>.</exception>
        [Rpc(SendTo.NotServer, AllowTargetOverride = true)]
        private void ExecuteCityOrTableCreationUnsafeWithResponseClientRpc(
            string serializedAction,
            RpcParams rpcParams = default)
        {
            if (ShouldSkipUnsafeRpcExecution(rpcParams) || sessionCancellation == null)
            {
                return;
            }

            CancellationToken cancellationToken = sessionCancellation.Token;
            if (!IsSessionActive(cancellationToken))
            {
                return;
            }

            AbstractNetAction action = ActionSerializer.Deserialize(serializedAction);
            if (action is not AddCityNetAction && action is not SpawnTableNetAction)
            {
                throw new System.Exception(
                    $"The action must be an {nameof(AddCityNetAction)} or a {nameof(SpawnTableNetAction)}.");
            }

            ExecuteCreationAndRespondAsync(action, cancellationToken).Forget();
        }

        /// <summary>
        /// Executes a city or table creation action and waits for its completion before responding to the server.
        /// Stops waiting when the original network session ends.
        /// </summary>
        /// <param name="action">The city or table creation action to execute.</param>
        /// <param name="cancellationToken">The token of the original network session.</param>
        /// <returns>A task that completes after sending the response or abandoning the wait.</returns>
        private async UniTask ExecuteCreationAndRespondAsync(
            AbstractNetAction action,
            CancellationToken cancellationToken)
        {
            try
            {
                action.ExecuteOnClient();
                if (action is AddCityNetAction cityAction)
                {
                    if (LocalPlayer.TryGetCitiesHolder(out CitiesHolder citiesHolder))
                    {
                        await UniTask.WaitUntil(() =>
                        {
                            if (!IsSessionActive(cancellationToken))
                            {
                                return true;
                            }

                            GameObject city = citiesHolder != null ? citiesHolder.Find(cityAction.TableID) : null;
                            return city != null && city.GetComponent<AbstractSEECity>() != null
                                && city.IsCodeCityDrawnAndActive();
                        }, cancellationToken: cancellationToken);
                    }
                    else
                    {
                        // This case should not actually occur, but it serves as a backup.
                        await UniTask.Delay(2000, cancellationToken: cancellationToken);
                    }
                }
                else
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                }

                if (IsSessionActive(cancellationToken))
                {
                    ClientResponseActionExecutionToServerRpc();
                }
            }
            catch (System.OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The network session ended before creation could be acknowledged.
            }
        }

        /// <summary>
        /// Executes an action, even if the sender and this client are the same. This is used
        /// for synchronizing server state.
        /// </summary>
        /// <param name="serializedAction">The serialized action to be broadcasted.</param>
        /// <param name="rpcParams">The additional RPC parameters.</param>
        [Rpc(SendTo.NotServer, AllowTargetOverride = true)]
        private void ExecuteActionUnsafeClientRpc(string serializedAction, RpcParams rpcParams = default)
        {
            if (ShouldSkipUnsafeRpcExecution(rpcParams))
            {
                return;
            }

            AbstractNetAction action = ActionSerializer.Deserialize(serializedAction);
            action.ExecuteOnClient();
        }

        /// <summary>
        /// Executes an action on the client.
        /// </summary>
        /// <param name="serializedAction">The serialized action to be broadcasted.</param>
        /// <param name="rpcParams">The additional RPC parameters.</param>
        [Rpc(SendTo.NotServer, AllowTargetOverride = true)]
        private void ExecuteActionClientRpc(string serializedAction, RpcParams rpcParams = default)
        {
            if (ShouldSkipUnsafeRpcExecution(rpcParams))
            {
                return;
            }

            AbstractNetAction action = ActionSerializer.Deserialize(serializedAction);
            if (action.Requester != NetworkManager.Singleton.LocalClientId)
            {
                action.ExecuteOnClient();
            }
        }

        /// <summary>
        /// Receives the fragments of a packet and performs the broadcast when all fragments of the packet are present.
        /// </summary>
        /// <param name="id">The packet id.</param>
        /// <param name="packetSize">The size of fragments of the packet.</param>
        /// <param name="currentFragment">The current fragment.</param>
        /// <param name="data">The data of the fragment.</param>
        /// <param name="rpcParams">Used to define recipients.</param>
        [Rpc(SendTo.NotServer, AllowTargetOverride = true)]
        public void ReceiveFragmentActionClientRpc(string id, int packetSize, int currentFragment, string data, RpcParams rpcParams = default)
        {
            if (IsHost || IsServer)
            {
                return;
            }
            if (rpcParams.Receive.SenderClientId != ServerClientId)
            {
                Debug.LogWarning($"Received a ExecuteActionClientRpc from client ID {rpcParams.Receive.SenderClientId}!\n");
                return;
            }
            Fragment fragment = new(id, packetSize, currentFragment, data);
            if (fragmentsGatherer.TryGetValue(fragment.PacketID, out List<Fragment> fragments))
            {
                fragments.Add(fragment);
            }
            else
            {
                List<Fragment> frags = new() { fragment };
                fragmentsGatherer.Add(fragment.PacketID, frags);
            }
            if (fragmentsGatherer.TryGetValue(fragment.PacketID, out List<Fragment> f)
                && Fragment.CombineFragments(f) != "")
            {
                ExecuteFragmentAction(fragment.PacketID);
            }
        }

        /// <summary>
        /// Performs the broadcast. First, the serialized string is assembled.
        /// </summary>
        /// <param name="key">The packet id.</param>
        private void ExecuteFragmentAction(string key)
        {
            if (fragmentsGatherer.TryGetValue(key, out List<Fragment> fragments))
            {
                string serializedAction = Fragment.CombineFragments(fragments);
                AbstractNetAction action = ActionSerializer.Deserialize(serializedAction);
                if (action.Requester != NetworkManager.Singleton.LocalClientId)
                {
                    action.ExecuteOnClient();
                }
                fragmentsGatherer.Remove(key);
            }
        }

        /// <summary>
        /// Initiates the synchronization process with the backend and game server.
        /// This RPC is called by the game server after the client has registered itself.
        /// </summary>
        /// <param name="backendServerId">The network id of the backend server.</param>
        /// <param name="backendDomain">The domain of the backend.</param>
        /// <param name="livekitUrl">The URL of the LiveKit server.</param>
        /// <param name="livekitRoom">The room name of the LiveKit room.</param>
        /// <param name="rpcParams">The additional RPC parameters.</param>
        [Rpc(SendTo.SpecifiedInParams)]
        private void SyncFilesClientRpc(
            string backendServerId,
            string backendDomain,
            string livekitUrl,
            string livekitRoom,
            RpcParams rpcParams = default)
        {
            if (IsHost || IsServer)
            {
                return;
            }

            if (rpcParams.Receive.SenderClientId != ServerClientId)
            {
                Debug.LogWarning($"Received a SyncFilesClientRpc from client ID {rpcParams.Receive.SenderClientId}!\n");
                return;
            }

            if (sessionCancellation == null || !IsSessionActive(sessionCancellation.Token))
            {
                return;
            }

            Network.ServerId = backendServerId;
            UserSetting.Instance.Network.BackendServerAPI = backendDomain;
            UserSetting.Instance.Video.LiveKitUrl = livekitUrl;
            UserSetting.Instance.Video.RoomName = livekitRoom;

            BackendSyncUtil.InitializeClientAsync(sessionCancellation.Token).Forget();
        }
    }
}
