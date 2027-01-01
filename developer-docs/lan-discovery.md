# Native LAN discovery

Native clients search immediately when the Join menu opens, then repeat the search
every five seconds while LAN is selected. UDP requests use port 47777 and retain
the existing application header. The game port comes from the host's response.

Responses carry the port and game name, then the host's player name, player count and
player limit. Hosts from before v1.176 stop after the game name, and clients from before
v1.176 ignore the rest, so old and new versions still list each other's rooms. Add any
new field at the end, and read it only if the response has more data.

Native LAN games take any number of players, so they send a limit of 0, which the list shows
as ∞. Enforcing a limit through Netcode's connection approval would change the network
configuration that clients must match, and so turn away older versions.

A room that leaves three searches in a row unanswered is dropped from the list before
the next one (`LanRoomList`), about 20 seconds after it closes. Fewer misses are
tolerated, because networks can lose UDP packets.

Each search sends to `255.255.255.255` and the subnet broadcast address of each
active IPv4 adapter, calculated using its actual subnet mask. Duplicate targets,
loopback and tunnel adapters, invalid masks, and /31 or /32 networks are excluded.
Interfaces are read again on each search to pick up network changes. Platforms
without adapter information retain the limited-broadcast fallback. A failed send
to one target does not cancel the other targets.

This helps machines with multiple connections, where the operating system may send
the limited broadcast over an adapter that cannot reach the host. It does not
discover arbitrary routed subnets: routers do not forward limited broadcasts,
and directed broadcasts are commonly blocked. See
[RFC 919](https://www.rfc-editor.org/rfc/rfc919) and
[RFC 2644](https://www.rfc-editor.org/rfc/rfc2644).

The scoreboard shows and shares the host's IP address as the room ID. It prefers the address of an
adapter with a gateway, then the address of the default route, because a host name can
resolve to loopback (Android, many Linux distributions) or to a virtual adapter (Windows).

An entered IP address always joins over the local network, and an entered six-character
room code always joins over the Internet, whichever list is showing. If a local host does
not answer within about 15 seconds, the player sees `network.browser.lan.failed`.

If a host is missing, try its reachable IPv4 address in the Room ID field. If this
works, game traffic is reachable even though discovery broadcasts may be blocked.
If it fails too, check firewall rules and guest Wi-Fi/client isolation, or use
Internet mode. Browser LAN remains limited to tabs of the same browser and origin;
see [browser LAN](browser-lan.md).

## Validation

Run `LanDiscoveryTests` and `BrowserLanTests` through the Unity CLI PlayMode runner.
The native tests cover subnet calculations, fallback, multiple UDP destinations,
response payloads, recoverable receive errors, failure cleanup, rapid stop/restart,
and socket cleanup using loopback sockets. Target iteration uses two entries for
127.0.0.1 so the tests do not require additional loopback aliases on macOS.

Before release, verify on two physical native devices:

1. Host a game on one device and open Join on the other. Check immediate discovery
   and joining, then reopen Join several times.
2. Enable a second adapter or VPN on the client, with the host reachable through
   the non-default adapter. Check that the host still appears.
3. Change the client's active network with Join open; check the next refresh.
4. Put the devices on routed subnets that block broadcasts but permit game traffic.
   Confirm manual IP joining still works. An empty discovery list is expected.
5. Repeat on supported mobile platforms, with local-network permission granted.
6. Host on Windows with a virtual adapter (Hyper-V, VirtualBox or a VPN) and on Android.
   Check that the scoreboard's room ID is the Wi-Fi or Ethernet address, and join with it.

Loopback tests cannot verify physical adapter routing, router policy, mobile
permissions, or firewall behavior.
