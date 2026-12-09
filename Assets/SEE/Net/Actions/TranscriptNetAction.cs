using System;
using SEE.Game.Avatars;
using SEE.Tools.MeetingSecretary;
using Unity.Netcode;
using UnityEngine;

namespace SEE.Net.Actions
{
    /// <summary>
    /// Sends one entry of the transcript of the voice chat (something the local
    /// player said, or the notice that the local player started or stopped the
    /// transcription) to all other players.
    /// </summary>
    public class TranscriptNetAction : AbstractNetAction
    {
        /// <summary>
        /// The name of the player who spoke. The server replaces it by the name of the
        /// player who actually sent this action (see <see cref="CompleteOnServer(ulong)"/>).
        /// </summary>
        public string Speaker;

        /// <summary>
        /// What the player said; empty for the notices.
        /// </summary>
        public string Text;

        /// <summary>
        /// The kind of the entry.
        /// </summary>
        public TranscriptEntryKind Kind;

        /// <summary>
        /// When the player began to speak or turned the transcription on or off
        /// (see <see cref="TranscriptEntry.Time"/>), as the ticks
        /// of a <see cref="DateTime"/> in UTC. A <see cref="DateTime"/> itself
        /// cannot be serialized.
        /// </summary>
        public long TimeUtcTicks;

        /// <summary>
        /// The transcript is not replayed to players who join later: they
        /// were not present when it was said. As a consequence, the server
        /// does not keep the entries either.
        /// </summary>
        public override bool ShouldBeSentToNewClient { get => false; }

        /// <summary>
        /// Constructor.
        /// </summary>
        /// <param name="entry">The entry to be sent.</param>
        public TranscriptNetAction(TranscriptEntry entry)
        {
            Speaker = entry.Speaker;
            Text = entry.Text;
            Kind = entry.Kind;
            TimeUtcTicks = entry.Time.Ticks;
        }

        /// <summary>
        /// Replaces <see cref="Speaker"/> and <see cref="AbstractNetAction.Requester"/> by
        /// the name and the ID of the client that actually sent this action. Otherwise, a
        /// modified client could make the others believe that another player said something,
        /// or started or stopped the transcription. An action from a client without a
        /// player is rejected.
        /// </summary>
        /// <param name="senderClientId">The ID of the client that sent this action.</param>
        /// <returns><see cref="ServerCompletion.Changed"/>, or <see cref="ServerCompletion.Rejected"/>
        /// if the client has no player.</returns>
        public override ServerCompletion CompleteOnServer(ulong senderClientId)
        {
            return CompleteWith(senderClientId, PlayerNameOf(senderClientId));
        }

        /// <summary>
        /// Like <see cref="CompleteOnServer(ulong)"/>, but with the name of the sender's
        /// player given, so that it can be tested without connected clients.
        /// </summary>
        /// <param name="senderClientId">The ID of the client that sent this action.</param>
        /// <param name="playerName">The name of the player of that client; null if it has none.</param>
        /// <returns><see cref="ServerCompletion.Changed"/>, or <see cref="ServerCompletion.Rejected"/>
        /// if <paramref name="playerName"/> is null.</returns>
        internal ServerCompletion CompleteWith(ulong senderClientId, string playerName)
        {
            if (playerName == null)
            {
                Debug.LogWarning($"A transcript entry of client {senderClientId}, who has no player, was dropped.\n");
                return ServerCompletion.Rejected;
            }
            Speaker = playerName;
            Requester = senderClientId;
            return ServerCompletion.Changed;
        }

        /// <summary>
        /// Returns the name of the player of the client with <paramref name="clientId"/>.
        /// Can be called only on the server.
        /// </summary>
        /// <param name="clientId">The ID of a connected client.</param>
        /// <returns>The name of the player, or null if the client has no player (yet).</returns>
        private static string PlayerNameOf(ulong clientId)
        {
            NetworkManager networkManager = NetworkManager.Singleton;
            if (networkManager != null
                && networkManager.ConnectedClients.TryGetValue(clientId, out NetworkClient client)
                && client.PlayerObject != null
                && PlayerNameMap.TryGetPlayerName(client.PlayerObject.NetworkObjectId, out string playerName))
            {
                return playerName;
            }
            return null;
        }

        /// <summary>
        /// Returns the transcript entry carried by this action.
        /// </summary>
        /// <returns>The entry made of the fields of this action.</returns>
        private TranscriptEntry ToEntry()
        {
            // The value comes from the network; a wrong value must not raise an exception.
            bool validTicks = TimeUtcTicks >= DateTime.MinValue.Ticks && TimeUtcTicks <= DateTime.MaxValue.Ticks;
            DateTime time = validTicks ? new DateTime(TimeUtcTicks, DateTimeKind.Utc) : DateTime.UtcNow;
            return new TranscriptEntry(Speaker, Text, time, Kind);
        }

        /// <summary>
        /// Adds the entry to the local transcript. This is run by all clients
        /// except for the sender, who has added the entry itself already.
        /// </summary>
        public override void ExecuteOnClient()
        {
            TranscriptLog.Add(ToEntry());
        }

        /// <summary>
        /// Adds the entry to the local transcript if this server is a host, that
        /// is, if a player is taking part on it.
        /// </summary>
        /// <remarks>A host never runs <see cref="ExecuteOnClient"/> (see
        /// <see cref="ActionNetwork"/>), so without this the player on the host
        /// would not see what the others say. A server without a player keeps nothing.</remarks>
        public override void ExecuteOnServer()
        {
            NetworkManager networkManager = NetworkManager.Singleton;
            if (networkManager != null && networkManager.IsHost && Requester != networkManager.LocalClientId)
            {
                TranscriptLog.Add(ToEntry());
            }
        }
    }
}
