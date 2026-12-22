namespace WC3LanGame.Core.Warcraft3.Types;

/// <param name="Version">Game version of the host, or null to detect it from the host's reply.</param>
public record HostInfo(string Hostname, WarcraftVersion? Version, WarcraftType GameType);
