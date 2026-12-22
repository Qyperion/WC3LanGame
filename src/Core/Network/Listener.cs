using System.Net;
using System.Net.Sockets;

namespace WC3LanGame.Core.Network;

internal sealed class Listener : IDisposable
{
    private static readonly TimeSpan AcceptRetryDelay = TimeSpan.FromMilliseconds(50);

    private readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    private readonly Action<Socket> _connectionHandler;
    private readonly CancellationToken _cancellationToken;

    public int Port => ((IPEndPoint)_socket.LocalEndPoint).Port;

    public Listener(Action<Socket> connectionHandler, CancellationToken cancellationToken)
    {
        _connectionHandler = connectionHandler;
        _cancellationToken = cancellationToken;
    }

    public void Run()
    {
        _socket.Bind(new IPEndPoint(IPAddress.Any, 0));
        _socket.Listen(20);

        Task.Run(AcceptLoopAsync, CancellationToken.None);
    }

    public void Dispose()
    {
        _socket.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (true)
            {
                try
                {
                    _connectionHandler(await _socket.AcceptAsync(_cancellationToken));
                }
                catch (SocketException)
                {
                    // The client gave up before it was accepted, others can still connect
                    await Task.Delay(AcceptRetryDelay, _cancellationToken);
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException)
        {
            // The listener is stopping
        }
    }
}
