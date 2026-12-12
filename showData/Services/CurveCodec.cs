using System.IO.Compression;
using showData.Models;

namespace showData.Services;

/// <summary>曲线压缩：版本 + 基准点 + VarInt 差分 + Deflate。</summary>
public static class CurveCodec
{
    private const byte Version = 1;

    public static byte[] Encode(IReadOnlyList<CurvePoint> points)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
        using (var writer = new BinaryWriter(deflate))
        {
            writer.Write(Version);
            writer.Write(points.Count);
            if (points.Count > 0)
            {
                writer.Write(points[0].OffsetMs);
                writer.Write(points[0].WeightMg);
                var prevOffset = points[0].OffsetMs;
                var prevWeight = points[0].WeightMg;
                for (var i = 1; i < points.Count; i++)
                {
                    WriteVarUInt(writer, (uint)ZigZag(points[i].OffsetMs - prevOffset));
                    WriteVarUInt(writer, (uint)ZigZag(points[i].WeightMg - prevWeight));
                    prevOffset = points[i].OffsetMs;
                    prevWeight = points[i].WeightMg;
                }
            }
        }

        return output.ToArray();
    }

    public static List<CurvePoint> Decode(byte[] data)
    {
        var result = new List<CurvePoint>();
        using var input = new MemoryStream(data);
        using var deflate = new DeflateStream(input, CompressionMode.Decompress);
        using var reader = new BinaryReader(deflate);
        if (reader.ReadByte() != Version) throw new InvalidDataException("未知的曲线编码版本");
        var count = reader.ReadInt32();
        if (count <= 0) return result;
        var offset = reader.ReadInt32();
        var weight = reader.ReadInt32();
        result.Add(new CurvePoint(offset, weight));
        for (var i = 1; i < count; i++)
        {
            offset += UnZigZag((int)ReadVarUInt(reader));
            weight += UnZigZag((int)ReadVarUInt(reader));
            result.Add(new CurvePoint(offset, weight));
        }

        return result;
    }

    private static int ZigZag(int v) => (v << 1) ^ (v >> 31);
    private static int UnZigZag(int v) => (v >> 1) ^ -(v & 1);

    private static void WriteVarUInt(BinaryWriter w, uint value)
    {
        while (value >= 0x80)
        {
            w.Write((byte)(value | 0x80));
            value >>= 7;
        }

        w.Write((byte)value);
    }

    private static uint ReadVarUInt(BinaryReader r)
    {
        uint result = 0;
        var shift = 0;
        while (true)
        {
            var b = r.ReadByte();
            result |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return result;
            shift += 7;
            if (shift > 28) throw new InvalidDataException("VarInt 过长");
        }
    }
}
