using System.Net;
using System.Net.Sockets;

namespace WC3LanGame.Core.Network;

/// <summary>
/// Relays one game connection between a local Warcraft III client and the host.
/// </summary>
internal sealed class TcpProxy : IDisposable
{
    private const int BufferSize = 8192;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromMilliseconds(500);

    private readonly Socket _hostSocket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    private readonly Socket _clientSocket;
    private readonly IPEndPoint _hostEndPoint;

    public TcpProxy(Socket clientSocket, IPEndPoint hostEndPoint)
    {
        _clientSocket = clientSocket;
        _hostEndPoint = hostEndPoint;
    }

    /// <exception cref="SocketException">The host cannot be reached.</exception>
    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        // The game sends small packets and waits for them, so do not let TCP hold them back
        _clientSocket.NoDelay = true;
        _hostSocket.NoDelay = true;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ConnectTimeout);

        try
        {
            await _hostSocket.ConnectAsync(_hostEndPoint, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SocketException((int)SocketError.TimedOut);
        }
    }

    /// <summary>Completes when either side has closed the connection.</summary>
    public async Task RelayAsync(CancellationToken cancellationToken)
    {
        var clientToHost = PumpAsync(_clientSocket, _hostSocket, cancellationToken);
        var hostToClient = PumpAsync(_hostSocket, _clientSocket, cancellationToken);

        await Task.WhenAny(clientToHost, hostToClient);

        // Let the other side finish what it was sending
        await Task.WhenAny(Task.WhenAll(clientToHost, hostToClient), Task.Delay(DrainTimeout, cancellationToken));
    }

    public void Dispose()
    {
        _hostSocket.Dispose();
        _clientSocket.Dispose();
    }

    private static async Task PumpAsync(Socket source, Socket destination, CancellationToken cancellationToken)
    {
        var buffer = new byte[BufferSize];

        try
        {
            int received;
            while ((received = await source.ReceiveAsync(buffer, cancellationToken)) > 0)
            {
                var sent = 0;
                while (sent < received)
                    sent += await destination.SendAsync(buffer.AsMemory(sent, received - sent), cancellationToken);
            }

            destination.Shutdown(SocketShutdown.Send);
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException or OperationCanceledException)
        {
            // The connection is broken or the proxy is stopping
        }
    }
}
