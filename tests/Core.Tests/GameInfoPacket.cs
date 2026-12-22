using System.Buffers.Binary;
using System.Text;

using WC3LanGame.Core.Warcraft3.Types;

namespace WC3LanGame.Core.Tests;

/// <summary>
/// Builds the reply of a Warcraft III host to the LAN game search.
/// </summary>
internal sealed record GameInfoPacket
{
    public byte[] NameBytes { get; init; } = "Local Game (Player)"u8.ToArray();
    public string Name { init => NameBytes = Encoding.UTF8.GetBytes(value); }
    public string MapPath { get; init; } = @"Maps\FrozenThrone\(4)LostTemple.w3x";
    public WarcraftVersion Version { get; init; } = WarcraftVersion.V1_26;
    public uint GameId { get; init; } = 1;
    public ushort Port { get; init; } = 6112;

    public byte[] ToBytes()
    {
        byte[] settings =
        [
            1, 2, 3, 4, 0, // game settings
            116, 0, 84, 0, // map width and height
            9, 8, 7, 6, // map checksum
            .. Encoding.UTF8.GetBytes(MapPath), 0,
            .. "Player"u8, 0,
            0,
            .. Enumerable.Range(1, 20).Select(value => (byte)value) // map SHA-1
        ];

        byte[] packet =
        [
            0xF7, 0x30, 0, 0,
            .. "PX3W"u8,
            .. UInt32((uint)Version),
            .. UInt32(GameId),
            .. UInt32(12345), // host uptime
            .. NameBytes, 0,
            0,
            .. Encode(settings), 0,
            .. UInt32(12), // slots
            .. UInt32(9), // game flags
            .. UInt32(2), // current players
            .. UInt32(4), // player slots
            .. UInt32(0),
            (byte)Port, (byte)(Port >> 8)
        ];
        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(2), (ushort)packet.Length);

        return packet;
    }

    private static byte[] UInt32(uint value) => BitConverter.GetBytes(value);

    // Part 3b of the packet specs: a mask byte goes before every 7 bytes, even bytes are incremented
    private static IEnumerable<byte> Encode(byte[] data)
    {
        foreach (var block in data.Chunk(7))
        {
            var mask = 1;
            for (var i = 0; i < block.Length; i++)
                mask |= (block[i] & 1) << (i + 1);

            yield return (byte)mask;

            foreach (var value in block)
                yield return (byte)(value | 1);
        }
    }
}
