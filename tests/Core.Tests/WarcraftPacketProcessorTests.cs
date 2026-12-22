using System.Buffers.Binary;
using System.Text;

using WC3LanGame.Core.Warcraft3;
using WC3LanGame.Core.Warcraft3.Types;

namespace WC3LanGame.Core.Tests;

public class WarcraftPacketProcessorTests
{
    [Fact]
    public void ParseGameInfoPacket_CompleteReply_ReadsGame()
    {
        var packet = new GameInfoPacket { GameId = 7, Port = 6113 }.ToBytes();

        var game = WarcraftPacketProcessor.ParseGameInfoPacket(packet);

        Assert.Equal(new GameInfo(7, "Local Game (Player)", 6113, WarcraftType.TheFrozenThrone, 26, 12, 2, 4,
            "(4)LostTemple.w3x", 116, 84), game);
    }

    [Fact]
    public void ParseGameInfoPacket_MapPathWithSlashes_ReadsMapName()
    {
        var packet = new GameInfoPacket { MapPath = "Maps/(6)DarkForest.w3m" }.ToBytes();

        Assert.Equal("(6)DarkForest.w3m", WarcraftPacketProcessor.ParseGameInfoPacket(packet)?.MapName);
    }

    [Fact]
    public void ParseGameInfoPacket_NameCutInsideCharacter_ReadsMap()
    {
        var name = Encoding.UTF8.GetBytes("Игра (Василь)");
        var packet = new GameInfoPacket { NameBytes = name[..^2] }.ToBytes();

        var game = WarcraftPacketProcessor.ParseGameInfoPacket(packet);

        Assert.NotNull(game);
        Assert.Equal("(4)LostTemple.w3x", game.MapName);
        Assert.Equal(116, game.MapWidth);
    }

    [Fact]
    public void ParseGameInfoPacket_IncompleteReply_ReturnsNull()
    {
        var packet = new GameInfoPacket().ToBytes();

        for (var length = 0; length < packet.Length; length++)
            Assert.Null(WarcraftPacketProcessor.ParseGameInfoPacket(packet.AsSpan(0, length)));
    }

    [Theory]
    [InlineData(0, 0xFF)] // not a LAN packet
    [InlineData(1, 0x2F)] // query instead of a reply
    [InlineData(4, 0x00)] // unknown game type
    public void ParseGameInfoPacket_ForeignPacket_ReturnsNull(int offset, byte value)
    {
        var packet = new GameInfoPacket().ToBytes();
        packet[offset] = value;

        Assert.Null(WarcraftPacketProcessor.ParseGameInfoPacket(packet));
    }

    [Fact]
    public void ParseGameInfoPacket_DamagedReply_DoesNotThrow()
    {
        var random = new Random(1);
        var original = new GameInfoPacket().ToBytes();

        for (var i = 0; i < 100_000; i++)
        {
            var packet = original.ToArray();
            for (var change = random.Next(1, 8); change > 0; change--)
                packet[random.Next(2, packet.Length)] = (byte)random.Next(256);

            WarcraftPacketProcessor.ParseGameInfoPacket(packet);
        }
    }

    [Fact]
    public void GenerateProxiedGameInfoPacket_DefaultName_ChangesNameAndPort()
    {
        var packet = new GameInfoPacket { Port = 6112 }.ToBytes();

        var proxied = WarcraftPacketProcessor.GenerateProxiedGameInfoPacket(packet, 54321);

        Assert.Equal(new GameInfoPacket { Name = "Proxy Game (Player)", Port = 54321 }.ToBytes(), proxied);
    }

    [Theory]
    [InlineData("Игра (Karzh)")]
    [InlineData("本地游戏 (Li)")]
    [InlineData("Gra")]
    [InlineData("Locals only")]
    public void GenerateProxiedGameInfoPacket_OtherName_ChangesOnlyPort(string name)
    {
        var packet = new GameInfoPacket { Name = name, Port = 6112 }.ToBytes();

        var proxied = WarcraftPacketProcessor.GenerateProxiedGameInfoPacket(packet, 54321);

        Assert.Equal(new GameInfoPacket { Name = name, Port = 54321 }.ToBytes(), proxied);
    }

    [Fact]
    public void GenerateQueriesForAllVersions_ReturnsQueryForEveryVersion()
    {
        var queries = WarcraftPacketProcessor.GenerateQueriesForAllVersions(WarcraftType.ReignOfChaos);

        Assert.Equal(Enumerable.Range(21, 9), queries.Select(query => BinaryPrimitives.ReadInt32LittleEndian(query.AsSpan(8))));
        Assert.All(queries, query => Assert.Equal("3RAW"u8.ToArray(), query[4..8]));
    }
}
