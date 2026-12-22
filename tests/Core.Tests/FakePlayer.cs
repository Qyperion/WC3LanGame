using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

namespace WC3LanGame.Core.Tests;

/// <summary>
/// Warcraft III on the player's computer: sees the announced games and joins them.
/// </summary>
internal sealed class FakePlayer : IDisposable
{
    private readonly Socket _udpSocket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);

    public IPEndPoint EndPoint { get; } = new(LoopbackAddress.Next(), 6112);
    public ConcurrentQueue<byte[]> Packets { get; } = [];

    public FakePlayer()
    {
        _udpSocket.Bind(EndPoint);
        _ = Task.Run(ReceivePacketsAsync);
    }

    public bool HasCancelledGame(uint gameId)
    {
        return Packets.Any(packet => packet[1] == 0x33 && BinaryPrimitives.ReadUInt32LittleEndian(packet.AsSpan(4)) == gameId);
    }

    public async Task<Socket> JoinGameAsync()
    {
        byte[] game = null;
        await Wait.UntilAsync(() => (game = Packets.LastOrDefault(packet => packet[1] == 0x30)) != null);

        Socket socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        await socket.ConnectAsync(IPAddress.Loopback, BinaryPrimitives.ReadUInt16LittleEndian(game.AsSpan(game.Length - 2)),
            TestContext.Current.CancellationToken);

        return socket;
    }

    public void Dispose() => _udpSocket.Dispose();

    private async Task ReceivePacketsAsync()
    {
        var buffer = new byte[2048];

        while (true)
        {
            try
            {
                var length = await _udpSocket.ReceiveAsync(buffer);
                Packets.Enqueue(buffer[..length]);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                return;
            }
        }
    }
}
