using System.Net;

using WC3LanGame.Core.Warcraft3.Types;

namespace WC3LanGame.Core.Network;

/// <param name="Game">Open lobby of the host, or null if the host only answers to ping.</param>
public record DiscoveredHost(IPAddress Address, GameInfo Game);
