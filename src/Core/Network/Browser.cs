using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

using WC3LanGame.Core.Warcraft3;
using WC3LanGame.Core.Warcraft3.Types;

namespace WC3LanGame.Core.Network;

/// <summary>
/// Queries the host for a LAN game and announces the found game on the local network.
/// All state changes and events happen on one background loop.
/// </summary>
internal sealed class Browser : IDisposable
{
    public const ushort WarcraftPort = 6112;

    private const int MaxSendFailures = 5;
    private static readonly TimeSpan QueryInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ReceiveRetryDelay = TimeSpan.FromMilliseconds(100);

    // Long enough to lose two replies in a row and still receive the third one
    private static readonly TimeSpan GameLostTimeout = TimeSpan.FromSeconds(3.5);

    private static readonly TimeSpan StopTimeout = TimeSpan.FromSeconds(1);
    private static readonly IPEndPoint AnyEndPoint = new(IPAddress.Any, 0);

    private readonly Socket _socket = UdpSocket.CreateForBroadcast();
    private readonly byte[] _receiveBuffer = new byte[2048];
    private readonly byte[][] _queries;
    private readonly HostInfo _hostInfo;
    private readonly int _proxyPort;
    private readonly IPEndPoint _announceEndPoint;
    private readonly CancellationToken _cancellationToken;

    private volatile IPEndPoint _hostEndPoint;
    private Task _loop = Task.CompletedTask;
    private int _sendFailures;
    private long _lastReplyTimestamp;
    private long _unansweredQueryTimestamp;

    public GameInfo CurrentGame { get; private set; }
    public int LatencyMs { get; private set; } = -1;
    public bool IsNetworkAvailable { get; private set; } = true;

    public IPAddress HostAddress
    {
        get => _hostEndPoint.Address;
        set => _hostEndPoint = new IPEndPoint(value, WarcraftPort);
    }

    /// <summary>Raised once for every lobby the host opens.</summary>
    public event EventHandler<GameInfo> GameFound;

    /// <summary>Raised for every reply of the host.</summary>
    public event EventHandler<GameInfo> GameUpdated;

    public event EventHandler GameLost;
    public event EventHandler NetworkLost;
    public event EventHandler NetworkRestored;

    /// <param name="cancellationToken">Stops the browser. Must be cancelled before <see cref="Dispose"/>.</param>
    public Browser(IPAddress hostAddress, int proxyPort, HostInfo hostInfo, IPEndPoint announceEndPoint,
        CancellationToken cancellationToken)
    {
        HostAddress = hostAddress;
        _proxyPort = proxyPort;
        _hostInfo = hostInfo;
        _announceEndPoint = announceEndPoint;
        _cancellationToken = cancellationToken;
        _queries = hostInfo.Version is { } version
            ? [WarcraftPacketProcessor.GenerateQueryForLanGamesPacket((uint)version, hostInfo.GameType)]
            : WarcraftPacketProcessor.GenerateQueriesForAllVersions(hostInfo.GameType);
    }

    public void Run()
    {
        _loop = Task.Run(RunLoopAsync, CancellationToken.None);
    }

    public void Dispose()
    {
        // The loop has to finish first: it removes the announced game from the local network
        _loop.Wait(StopTimeout);
        _socket.Dispose();
    }

    private async Task RunLoopAsync()
    {
        while (!_cancellationToken.IsCancellationRequested)
        {
            SendQueries();
            CheckGameLost();
            await ReceiveRepliesAsync();
        }

        if (CurrentGame != null)
            CancelAnnouncedGame(CurrentGame);
    }

    private void SendQueries()
    {
        try
        {
            foreach (var query in GetQueries())
                _socket.SendTo(query, _hostEndPoint);
        }
        catch (SocketException)
        {
            _sendFailures++;
            if (_sendFailures == MaxSendFailures)
            {
                IsNetworkAvailable = false;
                NetworkLost?.Invoke(this, EventArgs.Empty);
            }

            return;
        }

        _unansweredQueryTimestamp = Stopwatch.GetTimestamp();
        _sendFailures = 0;

        if (!IsNetworkAvailable)
        {
            IsNetworkAvailable = true;
            NetworkRestored?.Invoke(this, EventArgs.Empty);
        }
    }

    private byte[][] GetQueries()
    {
        // The version is known as soon as the host has replied
        return CurrentGame != null && _hostInfo.Version == null
            ? [WarcraftPacketProcessor.GenerateQueryForLanGamesPacket(CurrentGame.Version, _hostInfo.GameType)]
            : _queries;
    }

    private async Task ReceiveRepliesAsync()
    {
        using var interval = CancellationTokenSource.CreateLinkedTokenSource(_cancellationToken);
        interval.CancelAfter(QueryInterval);

        try
        {
            while (true)
            {
                try
                {
                    var result = await _socket.ReceiveFromAsync(_receiveBuffer, AnyEndPoint, interval.Token);
                    HandlePacket(_receiveBuffer.AsSpan(0, result.ReceivedBytes));
                }
                catch (SocketException)
                {
                    await Task.Delay(ReceiveRetryDelay, interval.Token);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Time for the next query, or the browser is stopping
        }
    }

    private void HandlePacket(ReadOnlySpan<byte> packet)
    {
        var game = WarcraftPacketProcessor.ParseGameInfoPacket(packet);
        if (game == null)
            return;

        if (_unansweredQueryTimestamp != 0)
        {
            LatencyMs = (int)Stopwatch.GetElapsedTime(_unansweredQueryTimestamp).TotalMilliseconds;
            _unansweredQueryTimestamp = 0;
        }

        var previousGame = CurrentGame;
        CurrentGame = game;
        _lastReplyTimestamp = Stopwatch.GetTimestamp();

        if (previousGame?.GameId != game.GameId)
        {
            if (previousGame != null)
                CancelAnnouncedGame(previousGame);

            GameFound?.Invoke(this, game);
        }

        GameUpdated?.Invoke(this, game);

        SendToLocalNetwork(WarcraftPacketProcessor.GenerateProxiedGameInfoPacket(packet, _proxyPort));
        SendToLocalNetwork(WarcraftPacketProcessor.GenerateGameAnnouncePacket(game));
    }

    private void CheckGameLost()
    {
        if (CurrentGame == null || Stopwatch.GetElapsedTime(_lastReplyTimestamp) <= GameLostTimeout)
            return;

        CancelAnnouncedGame(CurrentGame);
        CurrentGame = null;
        LatencyMs = -1;
        GameLost?.Invoke(this, EventArgs.Empty);
    }

    private void CancelAnnouncedGame(GameInfo game)
    {
        SendToLocalNetwork(WarcraftPacketProcessor.GenerateGameCancelledPacket(game.GameId));
    }

    private void SendToLocalNetwork(byte[] packet)
    {
        try
        {
            _socket.SendTo(packet, _announceEndPoint);
        }
        catch (SocketException)
        {
            // No local network right now, the next reply is announced again in a second
        }
    }
}
