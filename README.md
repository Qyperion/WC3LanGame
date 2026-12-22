# WC3LanGame

WC3LanGame is a Windows app for playing classic Warcraft III LAN games with people who are not on the same physical network. It lets players join a remote LAN hosted game by finding it through the host, publishing it again on the player's local network, and proxying Warcraft III connections back to the host.

The host still runs the real Warcraft III LAN game. WC3LanGame is not a matchmaking service, hosting service, or Battle.net replacement.

## Download

Get the latest release from [GitHub Releases](https://github.com/Qyperion/WC3LanGame/releases).

Release assets:

* `WC3LanGame.exe` is smaller and needs the [.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/11.0) installed on Windows.
* `WC3LanGame.NET.11.integrated.exe` is larger and includes .NET, so it is the easiest choice if you are not sure whether the runtime is installed.

## Features

* LAN-over-internet proxying for Warcraft III classic games, with dynamic local ports and multiple local clients.
* Local game announcements, usually shown as `Proxy Game`, with game/map details, players, clients, host, and latency.
* Network scanner that shows open games next to the host addresses, and automatic detection of the host's game version.
* Run WC3 / Stop WC3 actions with automatic or manual choice of the Warcraft III executable.
* A match in progress survives short network failures of the game search, and the app asks before it interrupts a match.
* Auto reconnect, tray controls and notifications, log on screen and in a file, saved settings, and Light/Dark/System themes.
* Supports Reign of Chaos, The Frozen Throne, and Warcraft III classic versions 1.21 to 1.29.

## Requirements

* Windows 10, 11 (64-bit). .NET 11 needs a CPU with SSE4.2, which almost all CPUs since 2011 have.
* Warcraft III classic version 1.21 to 1.29.
* Reign of Chaos or The Frozen Throne, matching the game being hosted.
* Network reachability from each player to the host over IPv4. Warcraft III does not support IPv6.
* Firewall, VPN, router, NAT, and ISP rules must allow the host's Warcraft III traffic.
* The host's Warcraft LAN service is queried on UDP port 6112. This port is fixed.
* The host's Warcraft III game connection must also be reachable over TCP, on the game port that the host announces.

For remote players, the recommended approach is [ZeroTier](https://www.zerotier.com/). It has a free tier and can put the host and players into one virtual local network, which usually avoids manual router port forwarding. After everyone joins the same ZeroTier network, use the host's ZeroTier IP address in WC3LanGame.

If players use another VPN, use the host's VPN address. If players connect over the public internet without a virtual LAN, the host usually needs port forwarding or another working NAT setup.

## Usage

### Host

* Start Warcraft III classic.
* Host a LAN game in Reign of Chaos or The Frozen Throne.
* Prefer putting everyone into one ZeroTier network, then share the host's ZeroTier IP address.
* Otherwise, make sure the host is reachable through the firewall, VPN, router, and NAT setup.

### Player

* Start WC3 Lan Game and select the hosted game type.
* Enter the host address, preferably the host's ZeroTier IP, or press Scan and choose the game in the host list.
* Leave the version on Auto, or choose the version of the host yourself.
* Connect, start Warcraft III with Run WC3 or manually, then open Local Area Network.
* Join the proxied game, usually shown as `Proxy Game`, and disconnect or use the tray menu when finished.

## How It Works

WC3LanGame queries the remote host's Warcraft LAN service on UDP port 6112. When it finds a game, it rewrites the LAN game announcement and broadcasts it on the player's local network.

Warcraft III then sees the remote game in the Local Area Network list as if it were nearby. When a local Warcraft III client joins, WC3LanGame accepts that local TCP connection on a dynamic proxy port and forwards it to the game port that the remote host announced.

With the Auto version the app asks for every supported version until the host replies. Warcraft III lists only the games of its own version, so the log warns you when the version on your computer seems to differ from the host's.

The bundled packet notes in [Warcraft III Game Packet Specs](docs/Warcraft%20III%20Game%20Packet%20Specs.md) document the LAN packets used by the proxy.

## Hosting Bots (GHost++, Aura)

WC3LanGame cannot find games hosted by bots such as GHost++ or Aura. These bots do not answer the LAN game search that WC3LanGame sends. Instead, each bot announces its lobby by sending the game information to UDP port 6112 every few seconds.

Players do not need WC3LanGame for these games. When the bot's announcement reaches a player, Warcraft III shows the game in the Local Area Network list and connects to the bot directly, using the port from the announcement. This also works when several bots host games on different ports.

To make the announcements reach remote players:

* Put the bot host and all players into one ZeroTier network.
* In the bot config (`ghost.cfg` or `aura.cfg`), set `udp_broadcasttarget` to the broadcast address of that network, then restart the bot. For example, for the ZeroTier network `10.147.17.0/24`:

  ```ini
  udp_broadcasttarget = 10.147.17.255
  ```

* Players start Warcraft III, open Local Area Network, and join the bot game.

Notes:

* Broadcast must be allowed in the ZeroTier network settings. It is allowed by default.
* Each player's firewall must allow incoming UDP 6112 for Warcraft III. Windows often treats a ZeroTier network as public, so check the public profile too.
* `udp_broadcasttarget` takes only one address. Players on the bot host's physical LAN stop seeing the games unless they also join the ZeroTier network.
* To test without changing the config, use the `!sendlan <player ZeroTier IP>` bot command while the lobby is open.

## Player Counts

WC3LanGame shows three player numbers:

* Current human players means people already occupying human player slots.
* Human slots means all slots that are available for human players, including slots already occupied by humans.
* Total slots means every lobby slot, including closed slots and computer players.

Warcraft III may show a different lobby count because it uses this calculation:

```text
total slots - human slots + current human players
```

## Screenshots

![WC3LanGame dark theme](docs/DarkTheme.png)

![WC3LanGame light theme](docs/LightTheme.png)

## Build From Source

Build on Windows with the .NET 11 SDK installed. The app targets `net11.0-windows` and Windows Forms.

From the repository root:

```powershell
dotnet restore WC3LanGame.slnx -p:SelfContained=false
dotnet build WC3LanGame.slnx --configuration Release --no-restore -p:SelfContained=false
dotnet run --project src/App/App.csproj
```

Run the tests:

```powershell
dotnet test --project tests/Core.Tests/Core.Tests.csproj
```

## Troubleshooting

### The Game Does Not Appear In Warcraft III

Check that the host is actively hosting a LAN game, the selected game type matches, the version is set to Auto, and the host address is correct. For remote play, prefer the host's ZeroTier IP. Also check firewall/VPN/NAT access to UDP 6112 and the TCP game connection, then reconnect and review the logs. If the game is hosted by a bot such as GHost++ or Aura, see [Hosting Bots](#hosting-bots-ghost-aura).

### The Game Appears, But Joining Fails

The host answers on UDP 6112, but does not accept the game connection over TCP. The log shows the address and the port that must be open on the host: allow it in the firewall, and forward it on the router if you play without a VPN.

### Warcraft III Executable Is Not Found Or Is Wrong

Make sure Warcraft III classic is installed. Press the `…` button next to Run WC3 to choose the executable, or start Warcraft III yourself.

### The Scanner Does Not Find A Host

The scanner finds open lobbies and computers that reply to ping. In networks larger than 1024 addresses, which are common for VPNs, it finds only open lobbies, and only if the VPN supports broadcast. It cannot see hosts behind NAT or outside your local/VPN routes. Enter the host address manually in those cases.

### Game Information Disappears After The Game Starts

This is expected. The host stops advertising the lobby when the match starts. While you are playing, the app shows `In game` and keeps your connection.

### `Proxy Game` Still Shows As `Local Game`

The app renames only the English default name `Local Game`. Games with other names, for example from other language versions, keep their original name while the proxy still works.

### Reporting A Problem

Right-click the log and choose Open log file, or open `%LOCALAPPDATA%\WC3LanGame\log.txt`, and attach it to the issue. The file contains IP addresses, so remove them if you want to keep them private.

## Credits

WC3LanGame keeps attribution to [WC3Proxy](https://github.com/leonardodino/wc3proxy), which provided the base network proxy approach.

Warcraft III is created by Blizzard Entertainment.

## License

This project is licensed under the MIT License. See [LICENSE.txt](LICENSE.txt).
