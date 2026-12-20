using System.Runtime.InteropServices;

namespace PoE2PriceTool.App;

/// <summary>
/// T67: Windows' power throttling of this process's execution speed (EcoQoS: lower clocks and efficient cores for a process it judges is in the
/// background - such as the app beside the game while the game is the active window). Settings' "Stay active when not clicked" turns it off for the
/// process (Off); turned off, Windows decides again (System). SetProcessInformation(ProcessPowerThrottling), Windows 10 1709 and later; on an older
/// Windows the call fails and nothing changes.
/// </summary>
static class PowerThrottling
{
    public enum Mode { System, Off, On }

    [StructLayout(LayoutKind.Sequential)]
    struct State { public uint Version; public uint ControlMask; public uint StateMask; }

    const int ProcessPowerThrottling = 4; // PROCESS_INFORMATION_CLASS
    const uint ExecutionSpeed = 0x1; // PROCESS_POWER_THROTTLING_EXECUTION_SPEED

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetProcessInformation(IntPtr process, int infoClass, ref State info, uint size);

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();

    /// <summary>Off: never throttled; System: Windows decides; On: always throttled (Claude's measurements only). False when Windows refused, with its
    /// error code in <paramref name="error"/> (GetLastError; 0 when it succeeded, 127 - ERROR_PROC_NOT_FOUND - on a Windows without the call).</summary>
    public static bool Set(Mode mode) => Set(mode, out _);

    public static bool Set(Mode mode, out int error)
    {
        error = 0;
        var state = new State
        {
            Version = 1, // PROCESS_POWER_THROTTLING_CURRENT_VERSION
            ControlMask = mode == Mode.System ? 0 : ExecutionSpeed,
            StateMask = mode == Mode.On ? ExecutionSpeed : 0,
        };
        try
        {
            if (SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref state, (uint)Marshal.SizeOf<State>())) return true;
            error = Marshal.GetLastWin32Error();
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            error = 127; // ERROR_PROC_NOT_FOUND
            return false;
        }
    }
}
