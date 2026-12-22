using System.Net;

using WC3LanGame.Core.Network;
using WC3LanGame.Core.Warcraft3.Types;

namespace WC3LanGame.Core.Tests;

public class NetworkScannerTests
{
    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("127.0.0.1", "127.0.0.1")]
    [InlineData(" 127.0.0.1 ", "127.0.0.1")]
    [InlineData("localhost", "127.0.0.1")]
    [InlineData("::1", null)]
    [InlineData(" ", null)]
    [InlineData("no-such-host.invalid", null)]
    public async Task ResolveHostAsync_ReturnsOnlyIPv4Address(string host, string expected)
    {
        var address = await NetworkScanner.ResolveHostAsync(host, CancellationToken);

        Assert.Equal(expected, address?.ToString());
    }

    [Theory]
    [InlineData("192.168.1.5", 24, 254)]
    [InlineData("192.168.1.5", 30, 2)]
    [InlineData("10.1.2.3", 22, 1022)]
    [InlineData("26.1.2.3", 8, 0)] // too large
    [InlineData("100.64.0.1", 32, 0)] // no neighbours
    public void GetNeighbourAddresses_ReturnsAddressesOfSmallNetworks(string address, int prefixLength, int expectedCount)
    {
        Assert.Equal(expectedCount, NetworkScanner.GetNeighbourAddresses(IPAddress.Parse(address), prefixLength).Count());
    }

    [Theory]
    [InlineData("192.168.1.5", 24, "192.168.1.255")]
    [InlineData("26.1.2.3", 8, "26.255.255.255")]
    [InlineData("100.64.0.1", 32, null)]
    public void GetBroadcastAddress_ReturnsLastAddressOfNetwork(string address, int prefixLength, string expected)
    {
        Assert.Equal(expected, NetworkScanner.GetBroadcastAddress(IPAddress.Parse(address), prefixLength)?.ToString());
    }

    [Fact]
    public async Task FindGamesAsync_ReturnsHostsWithOpenLobby()
    {
        using FakeHost host = new() { Version = WarcraftVersion.V1_29 };
        using FakeHost closedHost = new() { IsLobbyOpen = false };

        var games = await NetworkScanner.FindGamesAsync(
            [host.Address, closedHost.Address, LoopbackAddress.Next()], CancellationToken);

        var game = Assert.Single(games);
        Assert.Equal((host.Address, "Local Game (Player)", 29u), (game.Address, game.Game.Name, game.Game.Version));
    }
}
