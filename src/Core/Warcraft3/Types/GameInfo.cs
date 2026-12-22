namespace WC3LanGame.Core.Warcraft3.Types;

public record GameInfo(uint GameId, string Name, ushort Port, WarcraftType GameType, uint Version, uint SlotsCount,
    uint CurrentPlayersCount, uint PlayerSlotsCount, string MapName, ushort MapWidth, ushort MapHeight)
{
    public string VersionName => $"1.{Version}";

    public string MapSizeCategory => (MapWidth * MapHeight) switch
    {
        <= 13456 => "Small",
        < 26640 => "Medium",
        _ => "Huge"
    };
}
