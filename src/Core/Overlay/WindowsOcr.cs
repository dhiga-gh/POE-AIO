using System.Diagnostics;
using System.Runtime.InteropServices;
using PoE2PriceTool.Stash;

namespace PoE2PriceTool.Overlay;

/// <summary>
/// Windows' own text reader (Windows.Media.Ocr, part of Windows 10 and 11), for the Logbook rumours overlay (round 118). Dillon 12-27 22:41 UTC: "Can we
/// build an overlay that tells you what the bonuses are from said thing and whether or not they're good for optimal expeditioning inside of this game?"
/// The rumours show in the game's own pop-up on the Atlas, not on an item, so the game gives no text to copy: the pop-up is read from the screen.
/// CLAUDE-CHOICE(ocr-windows-own): Windows' reader called through its own COM interfaces, with no package and no download | IMPLIES: nothing new is
/// downloaded on his machine or by the friend's Update button, and the app's build folder stays where the Update button expects it; the interfaces'
/// ids and the order of their methods were read from Windows' own metadata on his machine (12-27: IOcrEngineStatics 5bffa85a..., IOcrEngine
/// 5a14bc41..., IOcrResult 9bd235b2..., ISoftwareBitmapStatics df0385db..., ICryptographicBufferStatics 320b7e22...), and a reader that Windows
/// cannot make (no text-reading language installed) leaves the overlay off with a line in the log.
/// One thread at a time. The thread that makes it must have the Windows runtime started (RoInitialize; done in TryCreate).
/// </summary>
public sealed class WindowsOcr : IDisposable
{
    static readonly Guid IidOcrEngineStatics = new("5bffa85a-3384-3540-9940-699120d428a8");
    static readonly Guid IidSoftwareBitmapStatics = new("df0385db-672f-4a9d-806e-c2442f343e86");
    static readonly Guid IidCryptographicBufferStatics = new("320b7e22-3cb0-4cdf-8663-1d28910065eb");
    static readonly Guid IidAsyncInfo = new("00000036-0000-0000-c000-000000000046");

    /// <summary>Windows.Graphics.Imaging.BitmapPixelFormat: Gray8 = 62.</summary>
    const int Gray8 = 62;
    /// <summary>Windows.Foundation.AsyncStatus: Started 0, Completed 1, Canceled 2, Error 3.</summary>
    const int Started = 0, Completed = 1;

    // The slots of each interface's methods: 0-2 IUnknown, 3-5 IInspectable, then the interface's own in the order of Windows' metadata.
    const int SlotTryCreateFromUserProfileLanguages = 10, SlotRecognizeAsync = 6, SlotGetResults = 8, SlotText = 8, SlotCreateFromByteArray = 9,
        SlotCreateCopyFromBuffer = 9, SlotStatus = 7, SlotErrorCode = 8, SlotCancel = 9, SlotClose = 10;

    IntPtr _engine, _bitmaps, _buffers;

    WindowsOcr(IntPtr engine, IntPtr bitmaps, IntPtr buffers) => (_engine, _bitmaps, _buffers) = (engine, bitmaps, buffers);

    /// <summary>Windows' reader in the languages of his Windows profile; null (and why) when Windows cannot make one.</summary>
    public static WindowsOcr? TryCreate(out string why)
    {
        why = "";
        IntPtr statics = IntPtr.Zero, engine = IntPtr.Zero, bitmaps = IntPtr.Zero, buffers = IntPtr.Zero;
        try
        {
            RoInitialize(1); // multi-threaded; S_FALSE when already started, RPC_E_CHANGED_MODE on a window's thread (which still works)
            if (Factory("Windows.Media.Ocr.OcrEngine", IidOcrEngineStatics, out statics) is var hr1 && hr1 < 0) { why = $"no text reader in Windows (0x{hr1:X8})"; return null; }
            var create = Method<GetPointer>(statics, SlotTryCreateFromUserProfileLanguages);
            if (create(statics, out engine) < 0 || engine == IntPtr.Zero) { why = "Windows has no text-reading language for this profile"; return null; }
            if (Factory("Windows.Graphics.Imaging.SoftwareBitmap", IidSoftwareBitmapStatics, out bitmaps) is var hr2 && hr2 < 0) { why = $"no picture type in Windows (0x{hr2:X8})"; return null; }
            if (Factory("Windows.Security.Cryptography.CryptographicBuffer", IidCryptographicBufferStatics, out buffers) is var hr3 && hr3 < 0) { why = $"no buffer type in Windows (0x{hr3:X8})"; return null; }
            var made = new WindowsOcr(engine, bitmaps, buffers);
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

    /// <summary>The words Windows reads in the picture, lines joined by spaces; null when the read failed or took longer than <paramref name="timeout"/>.</summary>
    public string? Read(GrayImage image, TimeSpan timeout)
    {
        if (_engine == IntPtr.Zero || image.Width <= 0 || image.Height <= 0 || image.Pixels.Length < image.Width * image.Height) return null;
        IntPtr buffer = IntPtr.Zero, bitmap = IntPtr.Zero, op = IntPtr.Zero, info = IntPtr.Zero, result = IntPtr.Zero, text = IntPtr.Zero;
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
            if (Method<GetPointer>(result, SlotText)(result, out text) < 0) return null;
            return Text(text);
        }
        finally
        {
            if (text != IntPtr.Zero) WindowsDeleteString(text);
            if (info != IntPtr.Zero) Method<Call>(info, SlotClose)(info);
            Free(result);
            Free(info);
            Free(op);
            Free(bitmap);
            Free(buffer);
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

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetPointer(IntPtr self, out IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetInt(IntPtr self, out int value);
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
