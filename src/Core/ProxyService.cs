using System.Net;
using System.Net.Sockets;

using WC3LanGame.Core.Network;
using WC3LanGame.Core.Warcraft3.Types;

namespace WC3LanGame.Core;

/// <summary>
/// Finds the game of one host, announces it locally and relays the players who join it.
/// Events are raised on background threads.
/// </summary>
public sealed class ProxyService : IDisposable
{
    private readonly CancellationTokenSource _cts = new();
    private readonly CancellationToken _token;

    private Listener _listener;
    private Browser _browser;
    private volatile IPAddress _hostAddress;
    private volatile ushort _gamePort;
    private int _connectionCount;
    private bool _disposed;

    internal IPEndPoint AnnounceEndPoint { get; init; } = new(IPAddress.Broadcast, Browser.WarcraftPort);
    internal TimeSpan AddressRefreshInterval { get; init; } = TimeSpan.FromSeconds(30);
    internal Func<string, CancellationToken, Task<IPAddress>> ResolveHost { get; init; } = NetworkScanner.ResolveHostAsync;

    public IPAddress HostAddress => _hostAddress;
    public GameInfo CurrentGame => _browser?.CurrentGame;
    public int LatencyMs => _browser?.LatencyMs ?? -1;
    public bool IsNetworkAvailable => _browser?.IsNetworkAvailable ?? true;
    public int ConnectionCount => Volatile.Read(ref _connectionCount);

    /// <summary>Raised once for every lobby the host opens.</summary>
    public event EventHandler<GameInfo> GameFound;

    /// <summary>Raised for every reply of the host.</summary>
    public event EventHandler<GameInfo> GameUpdated;

    /// <summary>Raised when the host stops announcing the lobby, for example because the match has started.</summary>
    public event EventHandler GameLost;

    public event EventHandler NetworkLost;
    public event EventHandler NetworkRestored;
    public event EventHandler HostAddressChanged;
    public event EventHandler ConnectionCountChanged;
    public event EventHandler<string> ConnectionFailed;
    public event EventHandler<string> Notification;

    public ProxyService()
    {
        _token = _cts.Token;
    }

    /// <exception cref="SocketException">The local port cannot be opened.</exception>
    /// <exception cref="InvalidOperationException">The host name cannot be resolved.</exception>
    /// <exception cref="OperationCanceledException">The service was disposed while starting.</exception>
    public async Task StartAsync(HostInfo hostInfo)
    {
        var address = await ResolveHost(hostInfo.Hostname, _token);
        _token.ThrowIfCancellationRequested();
        _hostAddress = address
                       ?? throw new InvalidOperationException($"Unable to find the IPv4 address of the host: {hostInfo.Hostname}");

        _listener = new Listener(client => _ = ServeClientAsync(client), _token);
        _listener.Run();

        _browser = new Browser(_hostAddress, _listener.Port, hostInfo, AnnounceEndPoint, _token);
        _browser.GameFound += (_, game) => GameFound?.Invoke(this, game);
        _browser.GameUpdated += Browser_GameUpdated;
        _browser.GameLost += (_, _) => GameLost?.Invoke(this, EventArgs.Empty);
        _browser.NetworkLost += (_, _) => NetworkLost?.Invoke(this, EventArgs.Empty);
        _browser.NetworkRestored += (_, _) => NetworkRestored?.Invoke(this, EventArgs.Empty);
        _browser.Run();

        if (!IPAddress.TryParse(hostInfo.Hostname, out _))
            _ = RefreshHostAddressAsync(hostInfo.Hostname);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _cts.Cancel();
        _listener?.Dispose();
        _browser?.Dispose();
        _cts.Dispose();
    }

    private void Browser_GameUpdated(object sender, GameInfo game)
    {
        _gamePort = game.Port;
        GameUpdated?.Invoke(this, game);
    }

    private async Task ServeClientAsync(Socket client)
    {
        var hostEndPoint = new IPEndPoint(_hostAddress, _gamePort);
        using var proxy = new TcpProxy(client, hostEndPoint);

        try
        {
            Notification?.Invoke(this, $"Player connected from {client.RemoteEndPoint}");
            await proxy.ConnectAsync(_token);
        }
        catch (SocketException e)
        {
            ConnectionFailed?.Invoke(this, $"Unable to reach the game at {hostEndPoint} over TCP: {e.Message}");
            return;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        ChangeConnectionCount(1);
        await proxy.RelayAsync(_token);
        ChangeConnectionCount(-1);

        if (!_token.IsCancellationRequested)
            Notification?.Invoke(this, "Player disconnected");
    }

    private void ChangeConnectionCount(int change)
    {
        Interlocked.Add(ref _connectionCount, change);
        ConnectionCountChanged?.Invoke(this, EventArgs.Empty);
    }

    // The host may get a new address while the proxy waits for a game, for example with a dynamic DNS name
    private async Task RefreshHostAddressAsync(string hostname)
    {
        using PeriodicTimer timer = new(AddressRefreshInterval);

        try
        {
            while (await timer.WaitForNextTickAsync(_token))
            {
                if (CurrentGame != null || ConnectionCount > 0)
                    continue;

                var address = await ResolveHost(hostname, _token);
                if (address == null || address.Equals(_hostAddress))
                    continue;

                _hostAddress = address;
                _browser.HostAddress = address;
                HostAddressChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            // The service is stopping
        }
    }
}
