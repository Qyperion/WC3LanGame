using WC3LanGame.Core.Network;

namespace WC3LanGame.App;

/// <summary>
/// Scanned host in the drop-down list of the host address box.
/// </summary>
internal sealed record HostListItem(string Address, string Caption)
{
    public static HostListItem Create(DiscoveredHost host)
    {
        var address = host.Address.ToString();
        return host.Game == null
            ? new HostListItem(address, address)
            : new HostListItem(address, $"{address} \u2014 {host.Game.Name}, {host.Game.MapName}, {host.Game.VersionName}");
    }

    public override string ToString() => Caption;
}
