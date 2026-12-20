using System.Runtime.InteropServices;

namespace PoE2PriceTool.App.Overlay;

/// <summary>
/// The Alt overlay's one copy: Ctrl+C sent through SendInput while he holds Alt, so the game gets Ctrl+Alt+C (its advanced copy, with each modifier's
/// tier and side), and the clipboard's change count (GetClipboardSequenceNumber) to see the game's copy land. Nothing here reads keys: the keys are
/// GameKeyboard's (src/App/Game). Called by AltOverlayMode and by the agent's price_check (its "hovered" item, only while the game is in
/// front - MainWindow.AgentScreens.cs), and never by a check run.
/// </summary>
static class GameCopy
{
    /// <summary>The clipboard's change count: it goes up every time anything is put on the clipboard.</summary>
    public static uint ClipboardSequence() => GetClipboardSequenceNumber();

    /// <summary>Ctrl down, C down, C up, Ctrl up - one press, through SendInput. False when Windows took fewer than the four (another program blocked
    /// input); then the key-ups it did not take for keys it put down are sent on their own, so Ctrl or C is never left held. A game running as
    /// administrator drops the keys while SendInput still says it took all four (UIPI): AltOverlayMode says so when no copy comes.</summary>
    public static bool SendCtrlC()
    {
        INPUT[] inputs = [Key(VkControl, false), Key(VkC, false), Key(VkC, true), Key(VkControl, true)];
        var sent = (int)SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
        if (sent == inputs.Length) return true;
        // SendInput inserts the events in order and stops at the first it cannot: C is down after 2 of them, Ctrl after 1 to 3.
        var ups = new List<INPUT>();
        if (sent == 2) ups.Add(Key(VkC, true));
        if (sent is >= 1 and <= 3) ups.Add(Key(VkControl, true));
        if (ups.Count > 0) SendInput((uint)ups.Count, [.. ups], Marshal.SizeOf<INPUT>());
        return false;
    }

    // The key's scan code is filled in too (the virtual key is what is sent): a game that reads scan codes sees the same key.
    static INPUT Key(ushort vk, bool up) => new()
    {
        Type = InputKeyboard,
        U = new InputUnion { Ki = new KEYBDINPUT { Vk = vk, Scan = (ushort)MapVirtualKey(vk, MapvkVkToVsc), Flags = up ? KeyEventFKeyUp : 0 } },
    };

    // ---- Win32 ----

    const uint InputKeyboard = 1, KeyEventFKeyUp = 0x0002, MapvkVkToVsc = 0;
    const ushort VkControl = 0x11, VkC = 0x43;

    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint Type; public InputUnion U; }
    // The union is as big as its biggest member (MOUSEINPUT), so INPUT has Windows' size on 64-bit (40 bytes) and SendInput accepts it.
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT Mi; [FieldOffset(0)] public KEYBDINPUT Ki; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int Dx, Dy; public uint MouseData, Flags, Time; public IntPtr ExtraInfo; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public IntPtr ExtraInfo; }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
}
