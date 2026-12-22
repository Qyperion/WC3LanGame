using System.Net;
using System.Net.Sockets;

namespace WC3LanGame.Core.Network;

internal static class UdpSocket
{
    // SIO_UDP_CONNRESET: when enabled, an ICMP "port unreachable" reply makes the next receive call fail
    private const int ConnectionResetControlCode = unchecked((int)0x9800000C);

    public static Socket CreateForBroadcast()
    {
        Socket socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.IOControl(ConnectionResetControlCode, [0, 0, 0, 0], null);
        socket.EnableBroadcast = true;
        socket.Bind(new IPEndPoint(IPAddress.Any, 0));

        return socket;
    }
}
