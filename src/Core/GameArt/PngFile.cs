using System.Buffers.Binary;
using System.IO.Compression;

namespace PoE2PriceTool.GameArt;

/// <summary>
/// A picture written as PNG in our own code (the .NET runtime's zlib, no package): 8-bit RGBA, straight alpha, each row filtered "Up" (or none for the
/// first). The command line is not a Windows-only program, so it cannot use WPF's encoder; the window reads these files with Windows' own PNG codec.
/// </summary>
public static class PngFile
{
    static readonly uint[] Crc = MakeCrc();

    public static byte[] Encode(ArtPixels p)
    {
        int w = p.Width, h = p.Height, rowBytes = w * 4;
        // Rows of RGBA, each led by its filter byte.
        var raw = new byte[(rowBytes + 1) * h];
        for (var y = 0; y < h; y++)
        {
            var o = y * (rowBytes + 1);
            var filter = y == 0 ? (byte)0 : (byte)2;   // 2 = Up: the byte above subtracted - smaller files for these pictures' smooth columns
            raw[o] = filter;
            for (var x = 0; x < w; x++)
            {
                var s = (y * w + x) * 4;
                byte r = p.Bgra[s + 2], g = p.Bgra[s + 1], b = p.Bgra[s], a = p.Bgra[s + 3];
                var d = o + 1 + x * 4;
                if (filter == 2)
                {
                    var u = ((y - 1) * w + x) * 4;
                    r -= p.Bgra[u + 2]; g -= p.Bgra[u + 1]; b -= p.Bgra[u]; a -= p.Bgra[u + 3];
                }
                raw[d] = r; raw[d + 1] = g; raw[d + 2] = b; raw[d + 3] = a;
            }
        }
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, w);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], h);
        ihdr[8] = 8;   // bit depth
        ihdr[9] = 6;   // RGBA
        ihdr[10] = ihdr[11] = ihdr[12] = 0;
        Chunk(ms, "IHDR", ihdr);
        using (var z = new MemoryStream())
        {
            using (var zs = new ZLibStream(z, CompressionLevel.Optimal, leaveOpen: true)) zs.Write(raw);
            Chunk(ms, "IDAT", z.GetBuffer().AsSpan(0, (int)z.Length));
        }
        Chunk(ms, "IEND", []);
        return ms.ToArray();
    }

    static void Chunk(Stream s, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> head = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(head, data.Length);
        for (var i = 0; i < 4; i++) head[4 + i] = (byte)type[i];
        s.Write(head);
        s.Write(data);
        var crc = 0xFFFFFFFFu;
        foreach (var b in head[4..]) crc = Crc[(crc ^ b) & 0xFF] ^ (crc >> 8);
        foreach (var b in data) crc = Crc[(crc ^ b) & 0xFF] ^ (crc >> 8);
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(tail, crc ^ 0xFFFFFFFFu);
        s.Write(tail);
    }

    static uint[] MakeCrc()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }
}
