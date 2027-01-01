/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System.Net;
using Unity.Netcode;

namespace Cgs.Play.Multiplayer
{
    public struct DiscoveryBroadcastData : INetworkSerializable
    {
        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            // Required by interface
        }
    }

    public struct DiscoveryResponseData : INetworkSerializable
    {
        public ushort Port;
        public string ServerName;
        public string HostName;
        public int PlayerCount;
        public int MaxPlayers;

        public override string ToString()
        {
            return RoomLabel.Format(ServerName, HostName, PlayerCount, MaxPlayers);
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Port);
            serializer.SerializeValue(ref ServerName);

            // Older versions send only the fields above, and ignore anything after them
            if (serializer.IsReader)
            {
                var reader = serializer.GetFastBufferReader();
                if (reader.Position >= reader.Length)
                    return;
            }

            HostName ??= string.Empty;
            serializer.SerializeValue(ref HostName);
            serializer.SerializeValue(ref PlayerCount);
            serializer.SerializeValue(ref MaxPlayers);
        }
    }

    public class CgsNetDiscovery : NetworkDiscovery<DiscoveryBroadcastData, DiscoveryResponseData>
    {
        public delegate void OnServerFoundDelegate(IPEndPoint ipEndPoint, DiscoveryResponseData discoveryResponseData);

        public OnServerFoundDelegate OnServerFound { get; set; }

        protected override bool ProcessBroadcast(IPEndPoint sender, DiscoveryBroadcastData broadCast,
            out DiscoveryResponseData response)
        {
            response = new DiscoveryResponseData
            {
                ServerName = CardGameManager.Current.Name,
                Port = CgsNetManager.Instance.Transport.ConnectionData.Port,
                HostName = Scoreboard.SavedPlayerName,
                PlayerCount = CgsNetManager.Instance.ConnectedClientsIds.Count,
                // Only Internet rooms are limited, by their relay
                MaxPlayers = RoomLabel.NoPlayerLimit
            };
            return true;
        }

        protected override void ResponseReceived(IPEndPoint sender, DiscoveryResponseData response)
        {
            OnServerFound(sender, response);
        }
    }
}
