using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

using WC3LanGame.Core.Warcraft3;
using WC3LanGame.Core.Warcraft3.Types;

namespace WC3LanGame.Core.Network;

public static class NetworkScanner
{
    private const int MaxParallelPings = 50;
    private const int PingTimeoutMs = 250;

    // Larger networks have too many addresses to try one by one, so they get only a broadcast query
    private const int MinPrefixLengthForFullScan = 22;

    // The first query to an address can be lost while Windows looks for its MAC address
    private const int QueryAttempts = 3;
    private static readonly TimeSpan QueryAttemptInterval = TimeSpan.FromMilliseconds(500);

    private static readonly IPEndPoint AnyEndPoint = new(IPAddress.Any, 0);

    /// <returns>IPv4 address, or null if there is none: Warcraft III does not support IPv6</returns>
    public static async Task<IPAddress> ResolveHostAsync(string host, CancellationToken cancellationToken = default)
    {
        host = host?.Trim();
        if (string.IsNullOrEmpty(host))
            return null;

        if (IPAddress.TryParse(host, out var ipAddress))
            return ipAddress.AddressFamily == AddressFamily.InterNetwork ? ipAddress : null;

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, cancellationToken);
            return addresses.FirstOrDefault();
        }
        catch (Exception e) when (e is SocketException or ArgumentException) // No such host is known, or the name is too long
        {
            return null;
        }
    }

    /// <summary>
    /// Looks for hosts in all networks of this computer: first come the hosts with an open lobby, then those that only
    /// answer to ping. Reports progress via optional IProgress (value 0.0 to 1.0).
    /// </summary>
    public static async Task<IReadOnlyList<DiscoveredHost>> FindHostsAsync(
        IProgress<double> progress = null, CancellationToken cancellationToken = default)
    {
        var localAddresses = GetLocalIPv4Addresses();
        var ownAddresses = localAddresses.Select(local => local.Address).ToHashSet();

        var hostAddresses = localAddresses
            .SelectMany(local => GetNeighbourAddresses(local.Address, local.PrefixLength))
            .Where(address => !ownAddresses.Contains(address))
            .Distinct()
            .ToList();

        var broadcastAddresses = localAddresses
            .Select(local => GetBroadcastAddress(local.Address, local.PrefixLength))
            .OfType<IPAddress>()
            .Distinct();

        // Sending thousands of queries takes a while, so keep it away from the caller's thread
        List<IPAddress> queryAddresses = [.. broadcastAddresses, .. hostAddresses];
        var findGames = Task.Run(() => FindGamesAsync(queryAddresses, cancellationToken), CancellationToken.None);
        var findActiveAddresses = FindActiveAddressesAsync(hostAddresses, progress, cancellationToken);

        var games = await findGames;
        var activeAddresses = await findActiveAddresses;

        return games
            .Where(game => !ownAddresses.Contains(game.Address))
            .Concat(activeAddresses
                .Except(games.Select(game => game.Address))
                .OrderBy(address => address.GetAddressBytes(), Comparer<byte[]>.Create((x, y) => x.AsSpan().SequenceCompareTo(y)))
                .Select(address => new DiscoveredHost(address, null)))
            .ToList();
    }

    /// <summary>
    /// Asks every address for an open lobby of any game version and type.
    /// </summary>
    internal static async Task<IReadOnlyList<DiscoveredHost>> FindGamesAsync(
        IReadOnlyCollection<IPAddress> addresses, CancellationToken cancellationToken)
    {
        byte[][] queries =
        [
            .. WarcraftPacketProcessor.GenerateQueriesForAllVersions(WarcraftType.TheFrozenThrone),
            .. WarcraftPacketProcessor.GenerateQueriesForAllVersions(WarcraftType.ReignOfChaos)
        ];

        ConcurrentDictionary<IPAddress, GameInfo> games = [];
        using var socket = UdpSocket.CreateForBroadcast();
        using var receiving = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var receive = ReceiveGamesAsync(socket, games, receiving.Token);

        try
        {
            for (var attempt = 0; attempt < QueryAttempts; attempt++)
            {
                foreach (var address in addresses.Where(address => !games.ContainsKey(address)))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    SendQueries(socket, queries, new IPEndPoint(address, Browser.WarcraftPort));
                }

                await Task.Delay(QueryAttemptInterval, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Scanning cancelled — return whatever was found so far
        }

        await receiving.CancelAsync();
        await receive;

        return games.Select(game => new DiscoveredHost(game.Key, game.Value)).ToList();
    }

    /// <returns>Addresses to try one by one. Empty for networks that are too large or have no other hosts</returns>
    internal static IEnumerable<IPAddress> GetNeighbourAddresses(IPAddress localAddress, int prefixLength)
    {
        return prefixLength < MinPrefixLengthForFullScan
            ? []
            : IPNetwork2.Parse($"{localAddress}/{prefixLength}").ListIPAddress(Filter.Usable);
    }

    /// <returns>null for point-to-point networks, which have no broadcast address</returns>
    internal static IPAddress GetBroadcastAddress(IPAddress localAddress, int prefixLength)
    {
        return prefixLength > 30
            ? null
            : IPNetwork2.Parse($"{localAddress}/{prefixLength}").Broadcast;
    }

    private static List<UnicastIPAddressInformation> GetLocalIPv4Addresses()
    {
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(inter => inter.OperationalStatus == OperationalStatus.Up &&
                            inter.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(inter => inter.GetIPProperties().UnicastAddresses)
            .Where(address => address.Address.AddressFamily == AddressFamily.InterNetwork)
            .ToList();
    }

    private static void SendQueries(Socket socket, byte[][] queries, IPEndPoint endPoint)
    {
        try
        {
            foreach (var query in queries)
                socket.SendTo(query, endPoint);
        }
        catch (SocketException)
        {
            // This address is not reachable, continue with the others
        }
    }

    private static async Task ReceiveGamesAsync(Socket socket, ConcurrentDictionary<IPAddress, GameInfo> games,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[2048];

        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                var result = await socket.ReceiveFromAsync(buffer, AnyEndPoint, cancellationToken);
                var game = WarcraftPacketProcessor.ParseGameInfoPacket(buffer.AsSpan(0, result.ReceivedBytes));
                if (game != null)
                    games[((IPEndPoint)result.RemoteEndPoint).Address] = game;
            }
            catch (SocketException)
            {
                // Not a game reply, continue with the next one
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private static async Task<IReadOnlyCollection<IPAddress>> FindActiveAddressesAsync(
        List<IPAddress> addresses, IProgress<double> progress, CancellationToken cancellationToken)
    {
        var scannedCount = 0;
        ConcurrentBag<IPAddress> activeAddresses = [];
        ParallelOptions parallelOptions = new()
        {
            MaxDegreeOfParallelism = MaxParallelPings,
            CancellationToken = cancellationToken
        };

        try
        {
            await Parallel.ForEachAsync(addresses, parallelOptions, async (address, _) =>
            {
                if (await IsActiveAsync(address))
                    activeAddresses.Add(address);

                var current = Interlocked.Increment(ref scannedCount);
                progress?.Report((double)current / addresses.Count);
            });
        }
        catch (OperationCanceledException)
        {
            // Scanning cancelled — return whatever was found so far
        }

        return activeAddresses;
    }

    private static async Task<bool> IsActiveAsync(IPAddress address)
    {
        try
        {
            using Ping ping = new();
            var reply = await ping.SendPingAsync(address, PingTimeoutMs);
            return reply.Status == IPStatus.Success;
        }
        catch (PingException) // The network has gone while scanning
        {
            return false;
        }
    }
}
