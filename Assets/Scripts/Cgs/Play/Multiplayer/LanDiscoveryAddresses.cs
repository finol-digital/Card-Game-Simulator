/* This Source Code Form is subject to the terms of the Mozilla Public
 * License, v. 2.0. If a copy of the MPL was not distributed with this
 * file, You can obtain one at http://mozilla.org/MPL/2.0/. */

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Cgs.Play.Multiplayer
{
    internal static class LanDiscoveryAddresses
    {
        internal static IEnumerable<IPAddress> GetBroadcastAddresses()
        {
            // Retain the original discovery path on platforms without interface information.
            var addresses = new HashSet<IPAddress> { IPAddress.Broadcast };
            try
            {
                foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
                    AddBroadcastAddresses(network, addresses);
            }
            catch (NetworkInformationException)
            {
                // Interface information can become unavailable while networks change.
            }
            catch (NotSupportedException)
            {
                // Some player platforms do not implement interface enumeration.
            }
            catch (NotImplementedException)
            {
                // Older platform runtimes may expose an unimplemented API instead.
            }

            return addresses;
        }

        private static void AddBroadcastAddresses(NetworkInterface network, ISet<IPAddress> addresses)
        {
            try
            {
                if (!IsUsable(network))
                    return;

                foreach (var unicast in network.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                        continue;

                    var broadcast = GetBroadcastAddress(unicast.Address, unicast.IPv4Mask);
                    if (broadcast != null)
                        addresses.Add(broadcast);
                }
            }
            catch (NetworkInformationException)
            {
                // A disconnected adapter must not prevent discovery on the remaining ones.
            }
            catch (NotSupportedException)
            {
                // Keep the limited broadcast when an adapter cannot report its IPv4 mask.
            }
            catch (NotImplementedException)
            {
                // Keep searching other adapters if this runtime cannot report the mask.
            }
        }

        // Documentation address (RFC 5737): it only makes the system choose a route, as nothing is sent to it
        private const string RouteProbeAddress = "192.0.2.1";
        private const int RouteProbePort = 9;

        /// <summary>Finds the IPv4 address that other devices on the local network can use to reach this one.</summary>
        /// <remarks>
        /// The host name can resolve to loopback (Android, many Linux distributions) or to a virtual adapter (Windows).
        /// </remarks>
        internal static IPAddress GetLocalAddress()
        {
            var withGateway = new List<IPAddress>();
            var others = new List<IPAddress>();
            try
            {
                foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
                    AddLocalAddresses(network, withGateway, others);
            }
            catch (Exception e) when (IsInterfaceInformationUnavailable(e))
            {
                // The routed address does not need interface information.
            }

            return ChooseLocalAddress(GetRoutedAddress(), withGateway, others);
        }

        /// <summary>Prefers adapters with a gateway, because virtual adapters and VPNs usually have none.</summary>
        internal static IPAddress ChooseLocalAddress(IPAddress routed, IReadOnlyList<IPAddress> withGateway,
            IReadOnlyList<IPAddress> others)
        {
            if (withGateway.Count > 0)
                return routed != null && withGateway.Contains(routed) ? routed : withGateway[0];
            if (routed != null && !IPAddress.IsLoopback(routed) && !routed.Equals(IPAddress.Any))
                return routed;
            return others.Count > 0 ? others[0] : IPAddress.Loopback;
        }

        private static void AddLocalAddresses(NetworkInterface network, ICollection<IPAddress> withGateway,
            ICollection<IPAddress> others)
        {
            try
            {
                if (!IsUsable(network))
                    return;

                var properties = network.GetIPProperties();
                var addresses = HasGateway(properties) ? withGateway : others;
                foreach (var address in properties.UnicastAddresses.Select(unicast => unicast.Address)
                             .Where(address => address.AddressFamily == AddressFamily.InterNetwork &&
                                               !IPAddress.IsLoopback(address)))
                    addresses.Add(address);
            }
            catch (Exception e) when (IsInterfaceInformationUnavailable(e))
            {
                // Keep looking at the other adapters.
            }
        }

        private static bool HasGateway(IPInterfaceProperties properties)
        {
            try
            {
                return properties.GatewayAddresses.Any(gateway =>
                    gateway.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !gateway.Address.Equals(IPAddress.Any));
            }
            catch (Exception e) when (IsInterfaceInformationUnavailable(e))
            {
                // Android does not let apps read the routing table.
                return false;
            }
        }

        private static IPAddress GetRoutedAddress()
        {
            try
            {
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.Connect(IPAddress.Parse(RouteProbeAddress), RouteProbePort);
                return (socket.LocalEndPoint as IPEndPoint)?.Address;
            }
            catch (SocketException)
            {
                // There is no default route, such as on a network without Internet access.
                return null;
            }
        }

        private static bool IsUsable(NetworkInterface network) =>
            network.OperationalStatus == OperationalStatus.Up &&
            network.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
            network.NetworkInterfaceType != NetworkInterfaceType.Tunnel;

        private static bool IsInterfaceInformationUnavailable(Exception exception) => exception is
            NetworkInformationException or NotSupportedException or NotImplementedException or
            IOException or UnauthorizedAccessException;

        internal static IPAddress GetBroadcastAddress(IPAddress address, IPAddress mask)
        {
            if (address == null || mask == null ||
                address.AddressFamily != AddressFamily.InterNetwork ||
                mask.AddressFamily != AddressFamily.InterNetwork ||
                IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any))
                return null;

            var addressBytes = address.GetAddressBytes();
            var maskBytes = mask.GetAddressBytes();
            uint maskValue = 0;
            foreach (var value in maskBytes)
                maskValue = (maskValue << 8) | value;

            var hostBits = ~maskValue;
            // Reject missing/noncontiguous masks and /31 or /32 point-to-point addresses.
            if (maskValue == 0 || hostBits < 3 || (hostBits & (hostBits + 1)) != 0 ||
                addressBytes[0] >= 224)
                return null;

            for (var i = 0; i < addressBytes.Length; i++)
                addressBytes[i] = (byte)(addressBytes[i] | ~maskBytes[i]);

            return new IPAddress(addressBytes);
        }
    }
}
