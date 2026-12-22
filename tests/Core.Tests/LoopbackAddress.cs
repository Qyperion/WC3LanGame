using System.Net;

namespace WC3LanGame.Core.Tests;

internal static class LoopbackAddress
{
    private static int _last = 1;

    /// <summary>
    /// Every fake host and player gets its own address, because all of them use the same UDP port 6112.
    /// </summary>
    public static IPAddress Next() => new([127, 0, 1, (byte)Interlocked.Increment(ref _last)]);
}
