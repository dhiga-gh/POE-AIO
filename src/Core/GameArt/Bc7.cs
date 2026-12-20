namespace PoE2PriceTool.GameArt;

/// <summary>
/// One BC7 block (16 bytes, 4x4 texels) as Microsoft's "BC7 Format" and "BC7 Format Mode Reference" describe it: 8 modes of 1 to 3 subsets, each with
/// its own endpoint precision, p-bits, partition, rotation and 2-, 3- or 4-bit indices. A texel is a uint holding B, G, R, A from its lowest byte up.
/// A block of the reserved mode 8 decodes to transparent black, as the format says.
/// </summary>
static class Bc7
{
    // Per mode: subsets, partition bits, rotation bits, index selection bits, colour bits, alpha bits, endpoint p-bits, shared p-bits, index bits, second
    // index bits.
    static readonly (int Ns, int Pb, int Rb, int Isb, int Cb, int Ab, int Epb, int Spb, int Ib, int Ib2)[] Modes =
    [
        (3, 4, 0, 0, 4, 0, 1, 0, 3, 0),
        (2, 6, 0, 0, 6, 0, 0, 1, 3, 0),
        (3, 6, 0, 0, 5, 0, 0, 0, 2, 0),
        (2, 6, 0, 0, 7, 0, 1, 0, 2, 0),
        (1, 0, 2, 1, 5, 6, 0, 0, 2, 3),
        (1, 0, 2, 0, 7, 8, 0, 0, 2, 2),
        (1, 0, 0, 0, 7, 7, 1, 0, 4, 0),
        (2, 6, 0, 0, 5, 5, 1, 0, 2, 0),
    ];

    /// <summary>The 64 two-subset partitions: bit i set = texel i (row by row) is in subset 1.</summary>
    static readonly ushort[] Partition2 =
    [
        0xCCCC, 0x8888, 0xEEEE, 0xECC8, 0xC880, 0xFEEC, 0xFEC8, 0xEC80, 0xC800, 0xFFEC, 0xFE80, 0xE800, 0xFFE8, 0xFF00, 0xFFF0, 0xF000,
        0xF710, 0x008E, 0x7100, 0x08CE, 0x008C, 0x7310, 0x3100, 0x8CCE, 0x088C, 0x3110, 0x6666, 0x366C, 0x17E8, 0x0FF0, 0x718E, 0x399C,
        0xAAAA, 0xF0F0, 0x5A5A, 0x33CC, 0x3C3C, 0x55AA, 0x9696, 0xA55A, 0x73CE, 0x13C8, 0x324C, 0x3BDC, 0x6996, 0xC33C, 0x9966, 0x0660,
        0x0272, 0x04E4, 0x4E40, 0x2720, 0xC936, 0x936C, 0x39C6, 0x639C, 0x9336, 0x9CC6, 0x817E, 0xE718, 0xCCF0, 0x0FCC, 0x7744, 0xEE22,
    ];

    /// <summary>The 64 three-subset partitions, a digit per texel (row by row).</summary>
    static readonly string[] Partition3 =
    [
        "0011001102212222", "0001001122112221", "0000200122112211", "0222002200110111",
        "0000000011221122", "0011001100220022", "0022002211111111", "0011001122112211",
        "0000000011112222", "0000111111112222", "0000111122222222", "0012001200120012",
        "0112011201120112", "0122012201220122", "0011011211221222", "0011200122002220",
        "0001001101121122", "0111001120012200", "0000112211221122", "0022002200221111",
        "0111011102220222", "0001000122212221", "0000001101220122", "0000110022102210",
        "0122012200110000", "0012001211222222", "0110122112210110", "0000011012211221",
        "0022110211020022", "0110011020022222", "0011012201220011", "0000200022112221",
        "0000000211221222", "0222002200120011", "0011001200220222", "0120012001200120",
        "0000111122220000", "0120120120120120", "0120201212010120", "0011220011220011",
        "0011112222000011", "0101010122222222", "0000000021212121", "0022112200221122",
        "0022001100220011", "0220122102201221", "0101222222220101", "0000212121212121",
        "0101010101012222", "0222011102220111", "0002111200021112", "0000211221122112",
        "0222011101110222", "0002111211120002", "0110011001102222", "0000000021122112",
        "0110011022222222", "0022001100110022", "0022112211220022", "0000000000002112",
        "0002000100020001", "0222122202221222", "0101222222222222", "0111201122012220",
    ];

    /// <summary>The second subset's anchor texel in a two-subset partition.</summary>
    static readonly byte[] Anchor2 =
    [
        15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
        15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
        15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6,
        6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15,
    ];

    /// <summary>The second subset's anchor texel in a three-subset partition.</summary>
    static readonly byte[] Anchor3A =
    [
        3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3,
        3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15,
        8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15,
        3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3,
    ];

    /// <summary>The third subset's anchor texel in a three-subset partition.</summary>
    static readonly byte[] Anchor3B =
    [
        15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8,
        15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8,
        15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8,
        15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8,
    ];

    static readonly int[] W2 = [0, 21, 43, 64];
    static readonly int[] W3 = [0, 9, 18, 27, 37, 46, 55, 64];
    static readonly int[] W4 = [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64];

    static int[] Weights(int bits) => bits switch { 2 => W2, 3 => W3, _ => W4 };

    ref struct Bits(ReadOnlySpan<byte> b)
    {
        readonly ulong _lo = BitConverter.ToUInt64(b), _hi = BitConverter.ToUInt64(b[8..]);
        int _pos;

        public int Read(int n)
        {
            if (n == 0) return 0;
            ulong v;
            if (_pos >= 64) v = _hi >> (_pos - 64);
            else if (_pos + n <= 64) v = _lo >> _pos;
            else v = (_lo >> _pos) | (_hi << (64 - _pos));
            _pos += n;
            return (int)(v & ((1UL << n) - 1));
        }
    }

    public static void Block(ReadOnlySpan<byte> block, Span<uint> texels)
    {
        var mode = 0;
        while (mode < 8 && (block[0] & (1 << mode)) == 0) mode++;
        if (mode == 8)
        {
            texels.Clear();
            return;
        }
        var m = Modes[mode];
        var bits = new Bits(block);
        bits.Read(mode + 1);
        var partition = bits.Read(m.Pb);
        var rotation = bits.Read(m.Rb);
        var indexSelection = bits.Read(m.Isb);

        // Endpoints: [subset * 2 + end][channel R, G, B, A], read channel by channel, then end by end.
        Span<int> ep = stackalloc int[3 * 2 * 4];
        var ends = m.Ns * 2;
        for (var ch = 0; ch < 3; ch++)
            for (var e = 0; e < ends; e++) ep[e * 4 + ch] = bits.Read(m.Cb);
        for (var e = 0; e < ends; e++) ep[e * 4 + 3] = m.Ab > 0 ? bits.Read(m.Ab) : 255;

        var colourBits = m.Cb;
        var alphaBits = m.Ab;
        if (m.Epb > 0 || m.Spb > 0)
        {
            Span<int> p = stackalloc int[6];
            if (m.Epb > 0) for (var e = 0; e < ends; e++) p[e] = bits.Read(1);
            else for (var s = 0; s < m.Ns; s++) p[2 * s] = p[2 * s + 1] = bits.Read(1);
            for (var e = 0; e < ends; e++)
            {
                for (var ch = 0; ch < 3; ch++) ep[e * 4 + ch] = ep[e * 4 + ch] << 1 | p[e];
                if (m.Ab > 0) ep[e * 4 + 3] = ep[e * 4 + 3] << 1 | p[e];
            }
            colourBits++;
            if (m.Ab > 0) alphaBits++;
        }
        for (var e = 0; e < ends; e++)
        {
            for (var ch = 0; ch < 3; ch++) ep[e * 4 + ch] = Expand(ep[e * 4 + ch], colourBits);
            if (m.Ab > 0) ep[e * 4 + 3] = Expand(ep[e * 4 + 3], alphaBits);
        }

        // Which subset each texel is in, and the anchors (whose index is a bit shorter).
        Span<byte> subset = stackalloc byte[16];
        int anchor1 = -1, anchor2 = -1;
        if (m.Ns == 2)
        {
            for (var i = 0; i < 16; i++) subset[i] = (byte)((Partition2[partition] >> i) & 1);
            anchor1 = Anchor2[partition];
        }
        else if (m.Ns == 3)
        {
            var row = Partition3[partition];
            for (var i = 0; i < 16; i++) subset[i] = (byte)(row[i] - '0');
            anchor1 = Anchor3A[partition];
            anchor2 = Anchor3B[partition];
        }

        Span<int> idx = stackalloc int[16];
        Span<int> idx2 = stackalloc int[16];
        for (var i = 0; i < 16; i++)
            idx[i] = bits.Read(i == 0 || i == anchor1 || i == anchor2 ? m.Ib - 1 : m.Ib);
        if (m.Ib2 > 0)
            for (var i = 0; i < 16; i++) idx2[i] = bits.Read(i == 0 ? m.Ib2 - 1 : m.Ib2);

        int[] wc = Weights(m.Ib), wa = wc;
        if (m.Ib2 > 0)
        {
            // Mode 4's index selection bit swaps which index set gives the colour and which the alpha.
            if (indexSelection == 1) wc = Weights(m.Ib2);
            else wa = Weights(m.Ib2);
        }

        for (var i = 0; i < 16; i++)
        {
            var s = subset[i];
            int e0 = s * 2 * 4, e1 = (s * 2 + 1) * 4;
            int ic, ia;
            if (m.Ib2 == 0) ic = ia = idx[i];
            else if (indexSelection == 1) { ic = idx2[i]; ia = idx[i]; }
            else { ic = idx[i]; ia = idx2[i]; }
            var w = wc[ic];
            var r = Lerp(ep[e0], ep[e1], w);
            var g = Lerp(ep[e0 + 1], ep[e1 + 1], w);
            var b = Lerp(ep[e0 + 2], ep[e1 + 2], w);
            var a = m.Ab > 0 ? Lerp(ep[e0 + 3], ep[e1 + 3], wa[ia]) : 255;
            switch (rotation)
            {
                case 1: (a, r) = (r, a); break;
                case 2: (a, g) = (g, a); break;
                case 3: (a, b) = (b, a); break;
            }
            texels[i] = (uint)(b | g << 8 | r << 16 | a << 24);
        }
    }

    static int Expand(int v, int bits) => bits >= 8 ? v : (v << (8 - bits)) | (v >> (2 * bits - 8));

    static int Lerp(int e0, int e1, int w) => ((64 - w) * e0 + w * e1 + 32) >> 6;
}
