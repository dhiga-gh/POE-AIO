using System.Buffers.Binary;

namespace PoE2PriceTool.GameArt;

/// <summary>A decoded picture: its size and its pixels as 8-bit B, G, R, A as the file holds them (<see cref="DdsDecoder.Unpremultiply"/> makes a
/// premultiplied one straight), top row first; the format it came from.</summary>
public sealed record ArtPixels(int Width, int Height, byte[] Bgra, string Format);

/// <summary>
/// The game's .dds pictures decoded in our own code (no package): the first (largest) mip of a 2D texture. The formats read: BC1 (DXT1), BC2 (DXT3), BC3
/// (DXT5), BC4, BC5, BC7 - each by FourCC or by a DX10 header's DXGI format, sRGB or not - and uncompressed 32- and 24-bit pictures by their channel masks.
/// CLAUDE-CHOICE(dds-own-decoder): every format is decoded here, never by Windows' DDS codec (WIC) | IMPLIES: one decoder for the app, the command line
/// (which is not a Windows-only program) and the cache. VERIFIED 12-06 on a sample of 2,200 of the game's .dds: every 2DItems picture (400 of 11,764) is
/// R8G8B8A8_UNORM with a DX10 header and every skill icon (300 of 7,429) BC1_UNORM; Windows' codec read the BC1 ones only and refused R8G8B8A8, BC7 and
/// BC4. This decoder equalled Pfim (the LibGGPK3 release's decoder, used only for that check) pixel for pixel on R8G8B8A8 and BC7, and within 2 of 255
/// on BC1 and BC4 (rounding of the in-between colours).
/// CLAUDE-CHOICE(dds-srgb-as-is): an sRGB format's bytes are kept as they are (no conversion) | IMPLIES: the PNG holds the same values the game's file
/// holds, which a picture viewer shows as sRGB - the colours the game shows.
/// </summary>
public static class DdsDecoder
{
    const uint Dds = 0x20534444; // "DDS "

    /// <summary>The format's name from the header alone (no decode), e.g. "BC7_UNORM_SRGB (DX10 99)" or "DXT1"; "not a DDS" when it is not one.</summary>
    public static string FormatOf(ReadOnlySpan<byte> file)
    {
        if (file.Length < 128 || BinaryPrimitives.ReadUInt32LittleEndian(file) != Dds) return "not a DDS";
        return Describe(file, out _);
    }

    /// <summary>The picture, or throws <see cref="NotSupportedException"/> (a format not read here) / <see cref="InvalidDataException"/> (a broken file).</summary>
    public static ArtPixels Decode(ReadOnlySpan<byte> file)
    {
        if (file.Length < 128 || BinaryPrimitives.ReadUInt32LittleEndian(file) != Dds) throw new InvalidDataException("not a DDS file");
        var height = (int)BinaryPrimitives.ReadUInt32LittleEndian(file[12..]);
        var width = (int)BinaryPrimitives.ReadUInt32LittleEndian(file[16..]);
        if (width <= 0 || height <= 0 || width > 16384 || height > 16384) throw new InvalidDataException($"a DDS of {width}x{height}");
        var name = Describe(file, out var kind);
        var dataStart = kind.Dx10 ? 148 : 128;
        var data = file[dataStart..];
        // The data the header's size needs is checked before the picture is allocated (a broken header never asks for a gigabyte).
        long blocks = (long)((width + 3) / 4) * ((height + 3) / 4);
        long need = kind.Codec switch
        {
            Codec.Bc1 or Codec.Bc4 => blocks * 8,
            Codec.Bc2 or Codec.Bc3 or Codec.Bc5 or Codec.Bc7 => blocks * 16,
            Codec.Masks => (long)width * height * (kind.Bits / 8),
            _ => throw new NotSupportedException($"DDS format {name} is not read"),
        };
        if (data.Length < need) throw new InvalidDataException($"the DDS's data is short ({data.Length:N0} bytes for {width}x{height} {name}, {need:N0} needed)");
        var bgra = new byte[width * height * 4];
        switch (kind.Codec)
        {
            case Codec.Bc1: Blocks(data, width, height, 8, bgra, Bc.Bc1); break;
            case Codec.Bc2: Blocks(data, width, height, 16, bgra, Bc.Bc2); break;
            case Codec.Bc3: Blocks(data, width, height, 16, bgra, Bc.Bc3); break;
            case Codec.Bc4: Blocks(data, width, height, 8, bgra, Bc.Bc4); break;
            case Codec.Bc5: Blocks(data, width, height, 16, bgra, Bc.Bc5); break;
            case Codec.Bc7: Blocks(data, width, height, 16, bgra, Bc7.Block); break;
            case Codec.Masks: Uncompressed(data, width, height, kind, bgra); break;
            default: throw new NotSupportedException($"DDS format {name} is not read");
        }
        return new ArtPixels(width, height, bgra, name);
    }

    /// <summary>
    /// Un-premultiplies a picture in place when the game stored it premultiplied, and says whether it did. CONFIRMED 12-06 (the checker, CHKA A1): in
    /// 415 2DItems pictures no semi-transparent pixel's colour exceeds its alpha (1,497,119 pixels) and every transparent pixel is black - premultiplied;
    /// read as straight alpha, edges and glows drew too dark (a glow of 128 showed at about 64).
    /// CLAUDE-CHOICE(art-unpremultiply-when-it-fits): a picture with semi-transparent pixels and none whose colour exceeds its alpha is taken as
    /// premultiplied and divided by its alpha; any other picture is left as it is | IMPLIES: the PNGs hold straight alpha, as PNG means it; an opaque
    /// picture (the skill icons) and a straight-alpha picture with a bright edge are never changed; a straight picture whose soft edges are all darker
    /// than their alpha would be brightened at those edges (none such seen).
    /// </summary>
    public static bool Unpremultiply(ArtPixels p)
    {
        var b = p.Bgra;
        var semi = false;
        for (var i = 0; i < b.Length; i += 4)
        {
            var a = b[i + 3];
            if (b[i] > a || b[i + 1] > a || b[i + 2] > a) return false;
            if (a is > 0 and < 255) semi = true;
        }
        if (!semi) return false;
        for (var i = 0; i < b.Length; i += 4)
        {
            int a = b[i + 3];
            if (a is 0 or 255) continue;
            for (var c = 0; c < 3; c++) b[i + c] = (byte)Math.Min(255, (b[i + c] * 255 + a / 2) / a);
        }
        return true;
    }

    enum Codec { None, Bc1, Bc2, Bc3, Bc4, Bc5, Bc7, Masks }

    readonly record struct Kind(Codec Codec, bool Dx10, int Bits, uint R, uint G, uint B, uint A);

    static string Describe(ReadOnlySpan<byte> f, out Kind kind)
    {
        var pfFlags = BinaryPrimitives.ReadUInt32LittleEndian(f[80..]);
        var fourCc = BinaryPrimitives.ReadUInt32LittleEndian(f[84..]);
        var bits = (int)BinaryPrimitives.ReadUInt32LittleEndian(f[88..]);
        uint r = BinaryPrimitives.ReadUInt32LittleEndian(f[92..]), g = BinaryPrimitives.ReadUInt32LittleEndian(f[96..]),
             b = BinaryPrimitives.ReadUInt32LittleEndian(f[100..]), a = BinaryPrimitives.ReadUInt32LittleEndian(f[104..]);
        const uint FourCcFlag = 0x4, RgbFlag = 0x40, AlphaPixels = 0x1, Luminance = 0x20000;
        if ((pfFlags & FourCcFlag) != 0)
        {
            var cc = System.Text.Encoding.ASCII.GetString(f.Slice(84, 4));
            if (cc == "DX10")
            {
                if (f.Length < 148) { kind = default; return "DX10 (no header)"; }
                var dxgi = BinaryPrimitives.ReadUInt32LittleEndian(f[128..]);
                var (codec, dname, masks) = dxgi switch
                {
                    70 or 71 => (Codec.Bc1, "BC1_UNORM", default(Kind)),
                    72 => (Codec.Bc1, "BC1_UNORM_SRGB", default),
                    73 or 74 => (Codec.Bc2, "BC2_UNORM", default),
                    75 => (Codec.Bc2, "BC2_UNORM_SRGB", default),
                    76 or 77 => (Codec.Bc3, "BC3_UNORM", default),
                    78 => (Codec.Bc3, "BC3_UNORM_SRGB", default),
                    79 or 80 => (Codec.Bc4, "BC4_UNORM", default),
                    82 or 83 => (Codec.Bc5, "BC5_UNORM", default),
                    97 or 98 => (Codec.Bc7, "BC7_UNORM", default),
                    99 => (Codec.Bc7, "BC7_UNORM_SRGB", default),
                    27 or 28 or 29 => (Codec.Masks, dxgi == 29 ? "R8G8B8A8_UNORM_SRGB" : "R8G8B8A8_UNORM",
                        new Kind(Codec.Masks, true, 32, 0x000000FF, 0x0000FF00, 0x00FF0000, 0xFF000000)),
                    87 or 90 or 91 => (Codec.Masks, dxgi == 91 ? "B8G8R8A8_UNORM_SRGB" : "B8G8R8A8_UNORM",
                        new Kind(Codec.Masks, true, 32, 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000)),
                    88 or 92 or 93 => (Codec.Masks, "B8G8R8X8_UNORM", new Kind(Codec.Masks, true, 32, 0x00FF0000, 0x0000FF00, 0x000000FF, 0)),
                    _ => (Codec.None, "DXGI", default),
                };
                kind = codec == Codec.Masks ? masks : new Kind(codec, true, 0, 0, 0, 0, 0);
                return $"{dname} (DX10 {dxgi})";
            }
            kind = new Kind(cc switch
            {
                "DXT1" => Codec.Bc1,
                "DXT2" or "DXT3" => Codec.Bc2,
                "DXT4" or "DXT5" => Codec.Bc3,
                "ATI1" or "BC4U" => Codec.Bc4,
                "ATI2" or "BC5U" => Codec.Bc5,
                _ => Codec.None,
            }, false, 0, 0, 0, 0, 0);
            return cc.All(ch => ch is >= ' ' and <= '~') ? cc : $"FourCC 0x{fourCc:X8}";
        }
        if ((pfFlags & (RgbFlag | Luminance)) != 0 && bits is 32 or 24 or 16 or 8)
        {
            var hasA = (pfFlags & AlphaPixels) != 0;
            kind = new Kind(Codec.Masks, false, bits, r, g, b, hasA ? a : 0);
            return $"RGB{bits} R{r:X} G{g:X} B{b:X} A{(hasA ? a : 0):X}";
        }
        kind = default;
        return $"flags 0x{pfFlags:X} bits {bits}";
    }

    delegate void BlockDecoder(ReadOnlySpan<byte> block, Span<uint> texels);

    /// <summary>Decodes a block-compressed top mip: blocks of 4x4 texels, row by row; a block past the picture's edge is clipped.</summary>
    static void Blocks(ReadOnlySpan<byte> data, int width, int height, int blockBytes, byte[] bgra, BlockDecoder decode)
    {
        int bw = (width + 3) / 4, bh = (height + 3) / 4;
        if (data.Length < (long)bw * bh * blockBytes) throw new InvalidDataException($"the DDS's data is short ({data.Length} bytes for {bw}x{bh} blocks)");
        Span<uint> texels = stackalloc uint[16];
        var outPx = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bgra.AsSpan());
        for (var by = 0; by < bh; by++)
            for (var bx = 0; bx < bw; bx++)
            {
                decode(data.Slice((by * bw + bx) * blockBytes, blockBytes), texels);
                for (var y = 0; y < 4; y++)
                {
                    var py = by * 4 + y;
                    if (py >= height) break;
                    for (var x = 0; x < 4; x++)
                    {
                        var px = bx * 4 + x;
                        if (px >= width) break;
                        outPx[py * width + px] = texels[y * 4 + x];
                    }
                }
            }
    }

    static void Uncompressed(ReadOnlySpan<byte> data, int width, int height, Kind k, byte[] bgra)
    {
        var bpp = k.Bits / 8;
        var pitch = width * bpp;
        if (data.Length < (long)pitch * height) throw new InvalidDataException("the DDS's data is short");
        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var p = y * pitch + x * bpp;
                uint v = bpp switch
                {
                    4 => BinaryPrimitives.ReadUInt32LittleEndian(data[p..]),
                    3 => (uint)(data[p] | data[p + 1] << 8 | data[p + 2] << 16),
                    2 => BinaryPrimitives.ReadUInt16LittleEndian(data[p..]),
                    _ => data[p],
                };
                var o = (y * width + x) * 4;
                var rr = Channel(v, k.R);
                bgra[o + 0] = k.B == 0 && k.G == 0 ? rr : Channel(v, k.B);   // a luminance picture: one channel, grey
                bgra[o + 1] = k.B == 0 && k.G == 0 ? rr : Channel(v, k.G);
                bgra[o + 2] = rr;
                bgra[o + 3] = k.A == 0 ? (byte)255 : Channel(v, k.A);
            }
    }

    /// <summary>A channel's value scaled to 0-255 from its mask.</summary>
    static byte Channel(uint v, uint mask)
    {
        if (mask == 0) return 0;
        var shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
        var max = mask >> shift;
        var c = (v & mask) >> shift;
        return (byte)(max == 255 ? c : (c * 255 + max / 2) / max);
    }
}
