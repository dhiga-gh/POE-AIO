using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PoE2PriceTool.App.Agent;

/// <summary>
/// One Windows Job object for the processes the agent starts (claude.exe, and the MCP relay it starts in turn - a child joins its parent's job), set to
/// kill them all when the job's handle closes. The app holds the handle until it exits or EndAll ends the job (a fresh one is made for the next
/// process), so neither outlives the app: a normal close, a crash or a Task Manager kill all close it.
/// THREADS: any.
/// </summary>
static class AgentJob
{
    // Round 17 TH3 (his 14:17:43 log: "WARN Agent: Claude Code's process was not put in the app's job (Access is denied.)"): VERIFIED by the lead on
    // this PC, a process put in a job in the same moment that job is terminated is refused with error 5 (3 of 3); put in 3 s later it is taken. So a
    // terminated job is never used again: EndAll closes it and the next Add makes a fresh one.
    // CLAUDE-CHOICE(agent-fresh-job-after-terminate): after each EndAll (the 120 s timeout, the start watchdog's stop, the 60-minute idle end, a crash's
    // replacement, the app's close, and a cancel of the item-search model's process of its own - never a cancel of the kept-open one) the terminated job's handle is closed
    // (its processes are already being ended; KILL_ON_JOB_CLOSE would end them too) and the next process goes into a new job made at its Add, instead of
    // waiting for the terminate to finish | IMPLIES: the Claude Code started at once after an EndAll (the idle restart, a crash's or the watchdog's) is in
    // a job and reached by SetPriority and the next EndAll; nothing waits; one job object exists at a time (a new one per EndAll, the old one released).
    static readonly object Gate = new();
    static IntPtr _job;
    static bool _made;

    /// <summary>The job now, made when none is open (the first Add, or the first Add after an EndAll). Under Gate. Zero when Windows made none.</summary>
    static IntPtr Current()
    {
        if (_job == IntPtr.Zero && !_made)
        {
            _job = Create();
            _made = _job == IntPtr.Zero; // a job Windows would not make is not asked for again (as the Lazy before it)
        }
        return _job;
    }

    /// <summary>Puts a started process in the job; true when it is in. A process Windows will not put in it is logged and left to the turn's own
    /// timeout (and the start watchdog, ClaudeAgent).</summary>
    public static bool Add(Process p)
    {
        try
        {
            lock (Gate)
            {
                var job = Current();
                if (job != IntPtr.Zero && AssignProcessToJobObject(job, p.Handle)) return true;
            }
            Log.Warn($"Agent: Claude Code's process was not put in the app's job ({new Win32Exception(Marshal.GetLastWin32Error()).Message}); it ends with its turn.");
        }
        catch (InvalidOperationException) { } // it has already exited
        return false;
    }

    /// <summary>Round 17 TH3: whether the process is in the agent's job now (null when Windows cannot say) - for the log of a timeout or a watchdog
    /// stop, so a next time shows whether the job reached it.</summary>
    public static bool? Contains(Process p)
    {
        try
        {
            lock (Gate)
            {
                if (_job == IntPtr.Zero) return false;
                return IsProcessInJob(p.Handle, _job, out var inJob) ? inJob : null;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { return null; }
    }

    /// <summary>
    /// T74's cancel of a process of its own, the 120 s timeout and ClaudeAgent.EndKeptOpen(endJob): every process in the agent's job ended at once (TerminateJobObject) - Claude Code and each process it started, the MCP relay
    /// included. One question runs at a time, so the job holds only that question's processes. The job is then closed and the next process goes into a
    /// fresh one (agent-fresh-job-after-terminate).
    /// </summary>
    public static void EndAll()
    {
        Interlocked.Increment(ref _endAllCount);
        lock (Gate)
        {
            if (_job == IntPtr.Zero) return;
            if (!TerminateJobObject(_job, 1))
                Log.Warn($"Agent: the cancelled question's processes were not ended through the job ({new Win32Exception(Marshal.GetLastWin32Error()).Message}).");
            CloseHandle(_job);
            _job = IntPtr.Zero;
        }
    }

    /// <summary>
    /// agent-normal-while-answering (ClaudeAgent.AskOnceAsync): every process in the job - the kept-open Claude Code, the MCP relay it started and
    /// theirs - set to one priority class: normal while a question is answered, below normal while it starts, waits or restarts. A process that has
    /// ended meanwhile is passed over.
    /// </summary>
    public static void SetPriority(ProcessPriorityClass priority)
    {
        foreach (var id in Ids())
            try
            {
                using var p = Process.GetProcessById(id);
                if (p.PriorityClass != priority) p.PriorityClass = priority;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { }
    }

    static int _endAllCount;

    /// <summary>Claude's check runs only: how many times EndAll ran in this app run (a cancel must not run it: agent-cancel-keeps-session).</summary>
    internal static int EndAllCountForCheck => Volatile.Read(ref _endAllCount);

    /// <summary>Claude's check runs only: the ids of the processes in the job now (to see a cancel end them).</summary>
    internal static IReadOnlyList<int> ProcessIdsForCheck() => Ids();

    /// <summary>The ids of the processes in the job now (at most 64).</summary>
    static IReadOnlyList<int> Ids()
    {
        const int max = 64;
        var size = 8 + IntPtr.Size * max;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            lock (Gate)
                if (_job == IntPtr.Zero || !QueryInformationJobObject(_job, BasicProcessIdList, buffer, (uint)size, IntPtr.Zero)) return [];
            var count = Marshal.ReadInt32(buffer, 4);
            return [.. Enumerable.Range(0, Math.Min(count, max)).Select(i => (int)Marshal.ReadIntPtr(buffer, 8 + i * IntPtr.Size))];
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    static IntPtr Create()
    {
        var job = CreateJobObject(IntPtr.Zero, null);
        if (job == IntPtr.Zero) return IntPtr.Zero;
        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION { BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION { LimitFlags = KillOnJobClose } };
        var size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
        var ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(info, ptr, false);
            if (!SetInformationJobObject(job, ExtendedLimitInformation, ptr, (uint)size))
            {
                CloseHandle(job);
                return IntPtr.Zero;
            }
        }
        finally { Marshal.FreeHGlobal(ptr); }
        return job; // closed by EndAll, or by Windows when the app's process ends (the processes in it end with it)
    }

    // ---- Win32 ----

    const uint KillOnJobClose = 0x2000; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
    const int ExtendedLimitInformation = 9;

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass, SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IO_COUNTERS { public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount; }

    [StructLayout(LayoutKind.Sequential)]
    struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool TerminateJobObject(IntPtr job, uint exitCode);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool IsProcessInJob(IntPtr process, IntPtr job, out bool result);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool QueryInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length, IntPtr returned);
    const int BasicProcessIdList = 3;
}
