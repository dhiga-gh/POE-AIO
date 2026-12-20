using System.Buffers.Binary;

namespace PoE2PriceTool.GameArt;

/// <summary>
/// The BC1 to BC5 blocks (DXT1, DXT3, DXT5, ATI1, ATI2), each 4x4 texels, as Microsoft's "Texture Block Compression in Direct3D 11" describes them.
/// A texel is a uint holding B, G, R, A from its lowest byte up (the byte order of a 32-bit BGRA picture).
/// </summary>
static class Bc
{
    static uint Px(int r, int g, int b, int a) => (uint)(b | g << 8 | r << 16 | a << 24);

    static (int R, int G, int B) Rgb565(int c) => (((c >> 11) & 31) * 255 / 31, ((c >> 5) & 63) * 255 / 63, (c & 31) * 255 / 31);

    /// <summary>The colour half of a block (8 bytes). threeColour: BC1's rule (colour0 &lt;= colour1 gives 3 colours and transparent black); BC2 and
    /// BC3 always take 4 colours.</summary>
    static void Colours(ReadOnlySpan<byte> b, Span<uint> texels, bool bc1)
    {
        int c0 = BinaryPrimitives.ReadUInt16LittleEndian(b), c1 = BinaryPrimitives.ReadUInt16LittleEndian(b[2..]);
        var (r0, g0, b0) = Rgb565(c0);
        var (r1, g1, b1) = Rgb565(c1);
        Span<uint> pal = stackalloc uint[4];
        pal[0] = Px(r0, g0, b0, 255);
        pal[1] = Px(r1, g1, b1, 255);
        if (!bc1 || c0 > c1)
        {
            pal[2] = Px((2 * r0 + r1) / 3, (2 * g0 + g1) / 3, (2 * b0 + b1) / 3, 255);
            pal[3] = Px((r0 + 2 * r1) / 3, (g0 + 2 * g1) / 3, (b0 + 2 * b1) / 3, 255);
        }
        else
        {
            pal[2] = Px((r0 + r1) / 2, (g0 + g1) / 2, (b0 + b1) / 2, 255);
            pal[3] = 0;
        }
        var idx = BinaryPrimitives.ReadUInt32LittleEndian(b[4..]);
        for (var i = 0; i < 16; i++) texels[i] = pal[(int)(idx >> (2 * i)) & 3];
    }

    /// <summary>An 8-byte BC4 / BC3-alpha block: two end values and 3-bit indices into 8 (or 6 plus 0 and 255).</summary>
    static void Single(ReadOnlySpan<byte> b, Span<byte> values)
    {
        int a0 = b[0], a1 = b[1];
        Span<int> pal = stackalloc int[8];
        pal[0] = a0;
        pal[1] = a1;
        if (a0 > a1)
            for (var i = 1; i < 7; i++) pal[i + 1] = ((7 - i) * a0 + i * a1) / 7;
        else
        {
            for (var i = 1; i < 5; i++) pal[i + 1] = ((5 - i) * a0 + i * a1) / 5;
            pal[6] = 0;
            pal[7] = 255;
        }
        ulong bits = 0;
        for (var i = 0; i < 6; i++) bits |= (ulong)b[2 + i] << (8 * i);
        for (var i = 0; i < 16; i++) values[i] = (byte)pal[(int)(bits >> (3 * i)) & 7];
    }

    public static void Bc1(ReadOnlySpan<byte> b, Span<uint> t) => Colours(b, t, bc1: true);

    public static void Bc2(ReadOnlySpan<byte> b, Span<uint> t)
    {
        Colours(b[8..], t, bc1: false);
        var a = BinaryPrimitives.ReadUInt64LittleEndian(b);
        for (var i = 0; i < 16; i++) t[i] = (t[i] & 0x00FFFFFF) | (uint)((int)((a >> (4 * i)) & 15) * 17) << 24;
    }

    public static void Bc3(ReadOnlySpan<byte> b, Span<uint> t)
    {
        Colours(b[8..], t, bc1: false);
        Span<byte> a = stackalloc byte[16];
        Single(b, a);
        for (var i = 0; i < 16; i++) t[i] = (t[i] & 0x00FFFFFF) | (uint)a[i] << 24;
    }

    /// <summary>BC4: one channel, shown grey.</summary>
    public static void Bc4(ReadOnlySpan<byte> b, Span<uint> t)
    {
        Span<byte> v = stackalloc byte[16];
        Single(b, v);
        for (var i = 0; i < 16; i++) t[i] = Px(v[i], v[i], v[i], 255);
    }

    /// <summary>BC5: red and green (a normal map's two channels); blue 0.</summary>
    public static void Bc5(ReadOnlySpan<byte> b, Span<uint> t)
    {
        Span<byte> r = stackalloc byte[16], g = stackalloc byte[16];
        Single(b, r);
        Single(b[8..], g);
        for (var i = 0; i < 16; i++) t[i] = Px(r[i], g[i], 0, 255);
    }
}
