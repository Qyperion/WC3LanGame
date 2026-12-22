using System.Diagnostics;
using System.Net.Sockets;

using WC3LanGame.Core.Warcraft3.Types;

namespace WC3LanGame.Core.Tests;

public sealed class ProxyServiceTests : IDisposable
{
    private readonly FakePlayer _player = new();
    private readonly ProxyService _proxy;

    private static CancellationToken CancellationToken => TestContext.Current.CancellationToken;

    public ProxyServiceTests()
    {
        _proxy = new ProxyService { AnnounceEndPoint = _player.EndPoint };
    }

    public void Dispose()
    {
        _proxy.Dispose();
        _player.Dispose();
    }

    [Fact]
    public async Task StartAsync_PlayerJoinsGame_RelaysDataBothWays()
    {
        using FakeHost host = new();
        await _proxy.StartAsync(host.GetHostInfo());

        using var playerSocket = await _player.JoinGameAsync();
        using var hostSocket = await host.AcceptPlayerAsync();

        await AssertDeliveredAsync(playerSocket, hostSocket);
        await AssertDeliveredAsync(hostSocket, playerSocket);
        await Wait.UntilAsync(() => _proxy.ConnectionCount == 1);
    }

    [Fact]
    public async Task StartAsync_UnknownVersion_DetectsVersionOfHost()
    {
        using FakeHost host = new() { Version = WarcraftVersion.V1_29 };

        await _proxy.StartAsync(host.GetHostInfo(version: null));
        await Wait.UntilAsync(() => _proxy.CurrentGame != null);

        Assert.Equal("1.29", _proxy.CurrentGame.VersionName);
        // From now on the host gets one query a second instead of a query for every version
        await Wait.UntilAsync(() => host.LastQueriedVersions.TakeLast(2).All(version => version == 29));
    }

    [Fact]
    public async Task StartAsync_WrongVersion_DoesNotFindGame()
    {
        using FakeHost host = new() { Version = WarcraftVersion.V1_29 };

        await _proxy.StartAsync(host.GetHostInfo(WarcraftVersion.V1_26));
        await Wait.UntilAsync(() => host.LastQueriedVersions.Length >= 2);

        Assert.Null(_proxy.CurrentGame);
    }

    [Fact]
    public async Task LatencyMs_IsTimeBetweenQueryAndReply()
    {
        using FakeHost host = new() { ReplyDelay = TimeSpan.FromMilliseconds(200) };

        await _proxy.StartAsync(host.GetHostInfo(WarcraftVersion.V1_26));
        await Wait.UntilAsync(() => _proxy.CurrentGame != null && _proxy.LatencyMs >= 0);

        Assert.InRange(_proxy.LatencyMs, 190, 900);
    }

    [Fact]
    public async Task GameLost_MatchStarted_KeepsPlayerConnected()
    {
        using FakeHost host = new();
        await _proxy.StartAsync(host.GetHostInfo());
        using var playerSocket = await _player.JoinGameAsync();
        using var hostSocket = await host.AcceptPlayerAsync();

        host.IsLobbyOpen = false;
        await Wait.UntilAsync(() => _proxy.CurrentGame == null);

        Assert.Equal(1, _proxy.ConnectionCount);
        await AssertDeliveredAsync(playerSocket, hostSocket);
    }

    [Fact]
    public async Task GameLost_TwoRepliesAreLost_IsNotRaised()
    {
        using FakeHost host = new();
        var updatesCount = 0;
        var isGameLost = false;
        _proxy.GameUpdated += (_, _) => updatesCount++;
        _proxy.GameLost += (_, _) => isGameLost = true;
        await _proxy.StartAsync(host.GetHostInfo(WarcraftVersion.V1_26));
        await Wait.UntilAsync(() => updatesCount == 1);

        host.LostRepliesCount = 2;
        await Wait.UntilAsync(() => updatesCount == 2);

        Assert.False(isGameLost);
    }

    [Fact]
    public async Task ResetConnections_KeepPlayerConnected()
    {
        using FakeHost host = new();
        await _proxy.StartAsync(host.GetHostInfo());
        using var playerSocket = await _player.JoinGameAsync();
        using var hostSocket = await host.AcceptPlayerAsync();

        for (var i = 0; i < 10; i++)
        {
            var strayConnection = await _player.JoinGameAsync();
            strayConnection.LingerState = new LingerOption(true, 0);
            strayConnection.Dispose();
        }

        await AssertDeliveredAsync(playerSocket, hostSocket);
        using var secondPlayerSocket = await _player.JoinGameAsync();
        await Wait.UntilAsync(() => _proxy.ConnectionCount == 2);
    }

    [Fact]
    public async Task PlayerDisconnects_UpdatesConnectionCountAtOnce()
    {
        using FakeHost host = new();
        await _proxy.StartAsync(host.GetHostInfo());
        using var playerSocket = await _player.JoinGameAsync();
        await Wait.UntilAsync(() => _proxy.ConnectionCount == 1);

        playerSocket.Dispose();

        await Wait.UntilAsync(() => _proxy.ConnectionCount == 0, timeoutMs: 1500);
    }

    [Fact]
    public async Task HostClosesConnection_DeliversLastData()
    {
        using FakeHost host = new();
        await _proxy.StartAsync(host.GetHostInfo());
        using var playerSocket = await _player.JoinGameAsync();
        var hostSocket = await host.AcceptPlayerAsync();
        var data = new byte[200_000];
        Random.Shared.NextBytes(data);

        await hostSocket.SendAsync(data, CancellationToken);
        hostSocket.Dispose();

        await using NetworkStream stream = new(playerSocket);
        using MemoryStream received = new();
        await stream.CopyToAsync(received, CancellationToken);
        Assert.Equal(data, received.ToArray());
    }

    [Fact]
    public async Task ConnectionFailed_HostDoesNotAcceptPlayers_IsRaised()
    {
        using FakeHost host = new();
        string message = null;
        _proxy.ConnectionFailed += (_, text) => message = text;
        await _proxy.StartAsync(host.GetHostInfo());
        host.StopAcceptingPlayers();

        using var playerSocket = await _player.JoinGameAsync();

        await Wait.UntilAsync(() => message != null);
        Assert.Contains($"{host.Address}:{host.Port}", message);
        Assert.Equal(0, _proxy.ConnectionCount);
    }

    [Fact]
    public async Task GameFound_HostOpensNewLobby_ReplacesAnnouncedGame()
    {
        using FakeHost host = new();
        List<uint> foundGames = [];
        _proxy.GameFound += (_, game) => foundGames.Add(game.GameId);
        await _proxy.StartAsync(host.GetHostInfo());
        await Wait.UntilAsync(() => _proxy.CurrentGame?.GameId == 1);

        host.GameId = 2;
        await Wait.UntilAsync(() => _player.HasCancelledGame(1));

        await Wait.UntilAsync(() => _proxy.CurrentGame?.GameId == 2);
        Assert.Equal([1u, 2u], foundGames);
        Assert.False(_player.HasCancelledGame(2));
    }

    [Fact]
    public async Task Dispose_WithConnectedPlayer_IsFastAndCancelsGame()
    {
        using FakeHost host = new();
        await _proxy.StartAsync(host.GetHostInfo());
        using var playerSocket = await _player.JoinGameAsync();
        await Wait.UntilAsync(() => _proxy.ConnectionCount == 1);

        var startTimestamp = Stopwatch.GetTimestamp();
        _proxy.Dispose();

        Assert.InRange(Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds, 0, 500);
        await Wait.UntilAsync(() => _player.HasCancelledGame(1));
        await Wait.UntilAsync(() => _proxy.ConnectionCount == 0);
    }

    [Fact]
    public async Task HostAddressChanged_NameHasNewAddress_FindsGameThere()
    {
        using FakeHost host = new();
        var address = LoopbackAddress.Next();
        using ProxyService proxy = new()
        {
            AnnounceEndPoint = _player.EndPoint,
            AddressRefreshInterval = TimeSpan.FromMilliseconds(100),
            ResolveHost = (_, _) => Task.FromResult(address)
        };
        await proxy.StartAsync(new HostInfo("wc3.example.com", null, WarcraftType.TheFrozenThrone));

        address = host.Address;
        await Wait.UntilAsync(() => proxy.CurrentGame != null);

        Assert.Equal(host.Address, proxy.HostAddress);
    }

    [Fact]
    public async Task StartAsync_UnknownHostName_Throws()
    {
        HostInfo hostInfo = new("no-such-host.invalid", null, WarcraftType.TheFrozenThrone);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _proxy.StartAsync(hostInfo));
    }

    private static async Task AssertDeliveredAsync(Socket source, Socket destination)
    {
        byte[] data = [0xF7, 0x26, 8, 0, 1, 2, 3, 4];
        await source.SendAsync(data, CancellationToken);

        var received = new byte[data.Length];
        await using NetworkStream stream = new(destination, ownsSocket: false);
        await stream.ReadExactlyAsync(received, CancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(5), CancellationToken);

        Assert.Equal(data, received);
    }
}
