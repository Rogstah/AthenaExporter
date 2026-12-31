using System.IO.Compression;

namespace AthenaExporter;

internal static class Png
{
    public static void SaveSolid(string path, byte r, byte g, byte b)
    {
        const int size = 64;
        var row = new byte[1 + size * 3];
        for (var x = 0; x < size; x++)
        {
            row[1 + x * 3] = r;
            row[2 + x * 3] = g;
            row[3 + x * 3] = b;
        }

        using var pixels = new MemoryStream();
        using (var zlib = new ZLibStream(pixels, CompressionLevel.Optimal, true))
            for (var y = 0; y < size; y++)
                zlib.Write(row);

        using var file = File.Create(path);
        file.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        Chunk(file, "IHDR", new byte[] { 0, 0, 0, size, 0, 0, 0, size, 8, 2, 0, 0, 0 });
        Chunk(file, "IDAT", pixels.ToArray());
        Chunk(file, "IEND", Array.Empty<byte>());
    }

    private static void Chunk(Stream stream, string type, byte[] data)
    {
        var body = System.Text.Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        var crc = uint.MaxValue;
        foreach (var value in body)
        {
            crc ^= value;
            for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }

        stream.Write(BigEndian((uint)data.Length));
        stream.Write(body);
        stream.Write(BigEndian(~crc));
    }

    private static byte[] BigEndian(uint value) =>
        new[] { (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value };
}
