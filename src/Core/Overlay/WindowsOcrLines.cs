using System.Diagnostics;
using System.Runtime.InteropServices;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.Overlay;

/// <summary>One line Windows' reader read, with its box in the picture's dots (the box round all of its words).</summary>
public sealed record OcrTextLine(string Text, double X, double Y, double W, double H)
{
    public double Right => X + W;
    public double Bottom => Y + H;
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;

    /// <summary>The line in another picture's dots: scaled by <paramref name="by"/>, then moved by (dx, dy) - a part's lines put back in the whole's
    /// dots, or a smaller read's lines put back at full size.</summary>
    public OcrTextLine Moved(double dx, double dy, double by = 1) => new(Text, X * by + dx, Y * by + dy, W * by, H * by);
}

/// <summary>
/// Windows' own text reader (Windows.Media.Ocr), as WindowsOcr reads it, but giving each line with its place in the picture - for the desecration tiers
/// overlay over the Well of Souls, whose panel stands each option's tier on the row of that option. Dillon 12-29 ~05:45 UTC: "I would love
/// to get like a feature as well to do an overlay for what tier desecrations are."
/// CLAUDE-CHOICE(ocr-lines-own-class): a class of its own beside WindowsOcr, not a method added to it - WindowsOcr is sealed and its engine is private,
/// and this round's brief leaves that file to the Logbook overlay | IMPLIES: the few lines that start Windows' reader are in both files; folding this
/// ReadLines into WindowsOcr later (one reader for both overlays) changes neither overlay's reads. The interfaces' ids are WindowsOcr's (read from
/// Windows' metadata on his machine, 12-27); the slots added here follow the same metadata's order: IOcrResult Lines 6 (TextAngle 7, Text 8 - WindowsOcr
/// reads 8), IOcrLine Words 6 and Text 7, IOcrWord BoundingRect 6 and Text 7, IVectorView GetAt 6 and Size 7 - HYPOTHESIS until a read of a picture
/// with words in it gives lines with boxes (the check: well-check with a picture).
/// One thread at a time. The thread that makes it must have the Windows runtime started (RoInitialize; done in TryCreate).
/// </summary>
public sealed class WindowsOcrLines : IDisposable
{
    static readonly Guid IidOcrEngineStatics = new("5bffa85a-3384-3540-9940-699120d428a8");
    static readonly Guid IidSoftwareBitmapStatics = new("df0385db-672f-4a9d-806e-c2442f343e86");
    static readonly Guid IidCryptographicBufferStatics = new("320b7e22-3cb0-4cdf-8663-1d28910065eb");
    static readonly Guid IidAsyncInfo = new("00000036-0000-0000-c000-000000000046");

    /// <summary>Windows.Graphics.Imaging.BitmapPixelFormat: Gray8 = 62.</summary>
    const int Gray8 = 62;
    /// <summary>Windows.Foundation.AsyncStatus: Started 0, Completed 1.</summary>
    const int Started = 0, Completed = 1;

    // The slots of each interface's methods: 0-2 IUnknown, 3-5 IInspectable, then the interface's own in the order of Windows' metadata.
    const int SlotTryCreateFromUserProfileLanguages = 10, SlotRecognizeAsync = 6, SlotGetResults = 8, SlotCreateFromByteArray = 9, SlotCreateCopyFromBuffer = 9,
        SlotStatus = 7, SlotCancel = 9, SlotClose = 10, SlotLines = 6, SlotWords = 6, SlotLineText = 7, SlotBoundingRect = 6, SlotGetAt = 6, SlotSize = 7;

    /// <summary>
    /// The largest picture side read in one go.
    /// CLAUDE-CHOICE(ocr-lines-2400): a picture with a side over 2400 dots is read smaller, so its longer side is 2400 | IMPLIES: a 4K game's whole picture
    /// is read at 0.62 of its size. HYPOTHESIS that Windows' reader refuses bigger pictures (its OcrEngine.MaxImageDimension, not read on his machine).
    /// </summary>
    public const int MaxSide = 2400;

    IntPtr _engine, _bitmaps, _buffers;

    WindowsOcrLines(IntPtr engine, IntPtr bitmaps, IntPtr buffers) => (_engine, _bitmaps, _buffers) = (engine, bitmaps, buffers);

    /// <summary>Windows' reader in the languages of his Windows profile; null (and why) when Windows cannot make one.</summary>
    public static WindowsOcrLines? TryCreate(out string why)
    {
        why = "";
        IntPtr statics = IntPtr.Zero, engine = IntPtr.Zero, bitmaps = IntPtr.Zero, buffers = IntPtr.Zero;
        try
        {
            RoInitialize(1); // multi-threaded; S_FALSE when already started, RPC_E_CHANGED_MODE on a window's thread (which still works)
            if (Factory("Windows.Media.Ocr.OcrEngine", IidOcrEngineStatics, out statics) is var hr1 && hr1 < 0) { why = $"no text reader in Windows (0x{hr1:X8})"; return null; }
            if (Method<GetPointer>(statics, SlotTryCreateFromUserProfileLanguages)(statics, out engine) < 0 || engine == IntPtr.Zero)
            {
                why = "Windows has no text-reading language for this profile";
                return null;
            }
            if (Factory("Windows.Graphics.Imaging.SoftwareBitmap", IidSoftwareBitmapStatics, out bitmaps) is var hr2 && hr2 < 0) { why = $"no picture type in Windows (0x{hr2:X8})"; return null; }
            if (Factory("Windows.Security.Cryptography.CryptographicBuffer", IidCryptographicBufferStatics, out buffers) is var hr3 && hr3 < 0) { why = $"no buffer type in Windows (0x{hr3:X8})"; return null; }
            var made = new WindowsOcrLines(engine, bitmaps, buffers);
            (engine, bitmaps, buffers) = (IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            return made;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException or MarshalDirectiveException)
        {
            why = ex.Message.TrimEnd('.');
            return null;
        }
        finally
        {
            Free(statics);
            Free(engine);
            Free(bitmaps);
            Free(buffers);
        }
    }

    /// <summary>
    /// The lines Windows reads in the picture, top to bottom as Windows gives them, each with its box in the picture's dots; null when the read failed or
    /// took longer than <paramref name="timeout"/>. A picture with a side over MaxSide is read smaller and its lines put back at full size.
    /// </summary>
    public IReadOnlyList<OcrTextLine>? ReadLines(GrayImage image, TimeSpan timeout)
    {
        if (_engine == IntPtr.Zero || image.Width <= 0 || image.Height <= 0 || image.Pixels.Length < image.Width * image.Height) return null;
        var by = Math.Min(1.0, (double)MaxSide / Math.Max(image.Width, image.Height));
        var read = by < 1 ? image.Scaled(by) : image;
        var lines = ReadAsIs(read, timeout);
        return lines is null || by >= 1 ? lines : lines.Select(l => l.Moved(0, 0, 1 / by)).ToList();
    }

    List<OcrTextLine>? ReadAsIs(GrayImage image, TimeSpan timeout)
    {
        IntPtr buffer = IntPtr.Zero, bitmap = IntPtr.Zero, op = IntPtr.Zero, info = IntPtr.Zero, result = IntPtr.Zero, lines = IntPtr.Zero;
        try
        {
            if (Method<CreateFromByteArray>(_buffers, SlotCreateFromByteArray)(_buffers, (uint)(image.Width * image.Height), image.Pixels, out buffer) < 0) return null;
            if (Method<CreateCopyFromBuffer>(_bitmaps, SlotCreateCopyFromBuffer)(_bitmaps, buffer, Gray8, image.Width, image.Height, out bitmap) < 0) return null;
            if (Method<Recognize>(_engine, SlotRecognizeAsync)(_engine, bitmap, out op) < 0 || op == IntPtr.Zero) return null;
            var iid = IidAsyncInfo;
            if (Marshal.QueryInterface(op, in iid, out info) < 0) return null;
            var status = Method<GetInt>(info, SlotStatus);
            var clock = Stopwatch.StartNew();
            int now;
            while (status(info, out now) >= 0 && now == Started)
            {
                if (clock.Elapsed > timeout)
                {
                    Method<Call>(info, SlotCancel)(info);
                    return null;
                }
                Thread.Sleep(2);
            }
            if (now != Completed) return null;
            if (Method<GetPointer>(op, SlotGetResults)(op, out result) < 0 || result == IntPtr.Zero) return null;
            if (Method<GetPointer>(result, SlotLines)(result, out lines) < 0 || lines == IntPtr.Zero) return null;
            if (Method<GetUInt>(lines, SlotSize)(lines, out var count) < 0) return null;
            var found = new List<OcrTextLine>((int)count);
            for (uint i = 0; i < count; i++)
                if (Line(lines, i) is { } line) found.Add(line);
            return found;
        }
        finally
        {
            if (info != IntPtr.Zero) Method<Call>(info, SlotClose)(info);
            Free(lines);
            Free(result);
            Free(info);
            Free(op);
            Free(bitmap);
            Free(buffer);
        }
    }

    /// <summary>One line of the result: its text and the box round its words; null when Windows does not give it.</summary>
    static OcrTextLine? Line(IntPtr lines, uint index)
    {
        IntPtr line = IntPtr.Zero, text = IntPtr.Zero, words = IntPtr.Zero;
        try
        {
            if (Method<GetAt>(lines, SlotGetAt)(lines, index, out line) < 0 || line == IntPtr.Zero) return null;
            if (Method<GetPointer>(line, SlotLineText)(line, out text) < 0) return null;
            var said = Text(text);
            if (Method<GetPointer>(line, SlotWords)(line, out words) < 0 || words == IntPtr.Zero) return null;
            if (Method<GetUInt>(words, SlotSize)(words, out var count) < 0 || count == 0) return null;
            double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
            for (uint i = 0; i < count; i++)
            {
                var word = IntPtr.Zero;
                try
                {
                    if (Method<GetAt>(words, SlotGetAt)(words, i, out word) < 0 || word == IntPtr.Zero) continue;
                    if (Method<GetRect>(word, SlotBoundingRect)(word, out var box) < 0) continue;
                    left = Math.Min(left, box.X);
                    top = Math.Min(top, box.Y);
                    right = Math.Max(right, box.X + box.Width);
                    bottom = Math.Max(bottom, box.Y + box.Height);
                }
                finally { Free(word); }
            }
            return right < left ? null : new OcrTextLine(said, left, top, right - left, bottom - top);
        }
        finally
        {
            if (text != IntPtr.Zero) WindowsDeleteString(text);
            Free(words);
            Free(line);
        }
    }

    public void Dispose()
    {
        Free(_engine);
        Free(_bitmaps);
        Free(_buffers);
        (_engine, _bitmaps, _buffers) = (IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
    }

    static int Factory(string className, Guid iid, out IntPtr factory)
    {
        factory = IntPtr.Zero;
        var hr = WindowsCreateString(className, (uint)className.Length, out var name);
        if (hr < 0) return hr;
        try { return RoGetActivationFactory(name, ref iid, out factory); }
        finally { WindowsDeleteString(name); }
    }

    static string Text(IntPtr hstring)
    {
        if (hstring == IntPtr.Zero) return "";
        var chars = WindowsGetStringRawBuffer(hstring, out var length);
        return chars == IntPtr.Zero ? "" : Marshal.PtrToStringUni(chars, (int)length);
    }

    static T Method<T>(IntPtr obj, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size));

    static void Free(IntPtr obj)
    {
        if (obj != IntPtr.Zero) Marshal.Release(obj);
    }

    /// <summary>Windows.Foundation.Rect: four 32-bit floats.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct WinRect
    {
        public float X, Y, Width, Height;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetPointer(IntPtr self, out IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetInt(IntPtr self, out int value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetUInt(IntPtr self, out uint value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetAt(IntPtr self, uint index, out IntPtr item);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetRect(IntPtr self, out WinRect value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Call(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Recognize(IntPtr self, IntPtr bitmap, out IntPtr operation);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateFromByteArray(IntPtr self, uint length, [In] byte[] value, out IntPtr buffer);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateCopyFromBuffer(IntPtr self, IntPtr buffer, int format, int width, int height, out IntPtr bitmap);

    [DllImport("combase.dll")] static extern int RoInitialize(int type);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string source, uint length, out IntPtr hstring);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll")] static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);
}
