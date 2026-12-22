using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

using WC3LanGame.Core.Warcraft3.Types;

namespace WC3LanGame.Core.Tests;

/// <summary>
/// Warcraft III host on its own loopback address: answers the LAN game search and accepts players.
/// </summary>
internal sealed class FakeHost : IDisposable
{
    private readonly Socket _udpSocket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    private readonly Socket _tcpSocket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);

    public IPAddress Address { get; } = LoopbackAddress.Next();
    public ushort Port { get; }
    public WarcraftVersion Version { get; init; } = WarcraftVersion.V1_26;
    public TimeSpan ReplyDelay { get; init; }
    public volatile bool IsLobbyOpen = true;
    public volatile uint GameId = 1;
    public volatile int LostRepliesCount;
    public volatile uint[] LastQueriedVersions = [];

    public FakeHost()
    {
        _udpSocket.Bind(new IPEndPoint(Address, 6112));
        _tcpSocket.Bind(new IPEndPoint(Address, 0));
        _tcpSocket.Listen();
        Port = (ushort)((IPEndPoint)_tcpSocket.LocalEndPoint).Port;

        _ = Task.Run(AnswerQueriesAsync);
    }

    public HostInfo GetHostInfo(WarcraftVersion? version = null)
    {
        return new HostInfo(Address.ToString(), version, WarcraftType.TheFrozenThrone);
    }

    public ValueTask<Socket> AcceptPlayerAsync() => _tcpSocket.AcceptAsync(TestContext.Current.CancellationToken);

    public void StopAcceptingPlayers() => _tcpSocket.Dispose();

    public void Dispose()
    {
        _udpSocket.Dispose();
        _tcpSocket.Dispose();
    }

    private async Task AnswerQueriesAsync()
    {
        var buffer = new byte[2048];

        while (true)
        {
            try
            {
                var query = await _udpSocket.ReceiveFromAsync(buffer, new IPEndPoint(IPAddress.Any, 0));
                var version = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(8));
                LastQueriedVersions = [.. LastQueriedVersions.TakeLast(8), version];

                if (!IsLobbyOpen || version != (uint)Version || buffer[4] != 'P')
                    continue;

                if (LostRepliesCount > 0)
                {
                    LostRepliesCount--;
                    continue;
                }

                await Task.Delay(ReplyDelay);
                await _udpSocket.SendToAsync(
                    new GameInfoPacket { GameId = GameId, Port = Port, Version = Version }.ToBytes(), query.RemoteEndPoint);
            }
            catch (SocketException)
            {
                // The proxy has closed its socket
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }
}
