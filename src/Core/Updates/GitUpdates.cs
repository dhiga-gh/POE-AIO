using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PoE2PriceTool.Updates;

/// <summary>
/// Round 92 - Dillon 12-20 UTC: "Okay, can you build something out so that there's like a refresh button, it just pulls from the GitHub." (his 03:48
/// words before it: "make a public GitHub on my account for this, and then that way we can push our updates to it, and then my friend can just have
/// his Claude pull down the updates when they're available, rather than me having to send him patches like this.")
/// Where a git copy of the app stands against GitHub: git itself is asked (git status, git rev-list), nothing is read from .git by hand. The pull and
/// the build are tools/friend/pull-update.ps1's, run once the app has closed (the program's own files cannot be built over while it runs).
/// </summary>
public static class GitUpdates
{
    public enum Kind { NoGit, NotAGitCopy, UpToDate, Behind, Ahead, Diverged, OwnChanges, Failed }

    /// <summary>What the copy is against GitHub. Incoming: the subjects of the commits a pull would take (newest first, at most 10). Changed: the
    /// tracked files this copy changed (a pull is not made over them).</summary>
    public sealed record State(Kind Kind, int Behind, int Ahead, string? Head, IReadOnlyList<string> Incoming, IReadOnlyList<string> Changed, string? Words);

    /// <summary>The git copy's folder: the folder above the program holding both .git and PoE2PriceTool.slnx, else null.</summary>
    public static string? FindRepo(string startDir)
    {
        for (var dir = new DirectoryInfo(startDir); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "PoE2PriceTool.slnx")))
                return Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")) ? dir.FullName : null;
        return null;
    }

    /// <summary>Asks git where the copy stands. With fetch, GitHub is asked first (git fetch origin, up to a minute); without, the last fetch is used.</summary>
    public static State Check(string repo, bool fetch)
    {
        var version = Git(repo, TimeSpan.FromSeconds(15), "--version");
        if (version.Code != 0) return new State(Kind.NoGit, 0, 0, null, [], [], "git is not installed on this PC");
        if (Git(repo, TimeSpan.FromSeconds(15), "remote", "get-url", "origin").Code != 0)
            return new State(Kind.NotAGitCopy, 0, 0, null, [], [], "this folder is not a git copy taken from GitHub");
        var head = Git(repo, TimeSpan.FromSeconds(15), "rev-parse", "--short", "HEAD").Text.Trim();
        if (fetch)
        {
            // CLAUDE-CHOICE(update-fetch-minute): GitHub gets a minute to answer | IMPLIES: a PC offline sees "GitHub was not reached" after at most a minute.
            var f = Git(repo, TimeSpan.FromSeconds(60), "fetch", "--quiet", "origin");
            if (f.Code != 0) return new State(Kind.Failed, 0, 0, head, [], [], "GitHub was not reached: " + LastLine(f.Text));
        }
        var upstream = Git(repo, TimeSpan.FromSeconds(15), "rev-parse", "--abbrev-ref", "--symbolic-full-name", "@{u}");
        var remote = upstream.Code == 0 && upstream.Text.Trim().Length > 0 ? upstream.Text.Trim() : "origin/main";
        var counts = Git(repo, TimeSpan.FromSeconds(15), "rev-list", "--left-right", "--count", "HEAD..." + remote);
        if (counts.Code != 0) return new State(Kind.Failed, 0, 0, head, [], [], "git could not compare this copy with GitHub: " + LastLine(counts.Text));
        var parts = counts.Text.Split(new[] { '\t', ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        var ahead = parts.Length > 0 && int.TryParse(parts[0], out var a) ? a : 0;
        var behind = parts.Length > 1 && int.TryParse(parts[1], out var b) ? b : 0;
        List<string> incoming = behind == 0 ? [] : Lines(Git(repo, TimeSpan.FromSeconds(15), "log", "--format=%s", "-n", "10", "HEAD.." + remote).Text);
        var changed = Lines(Git(repo, TimeSpan.FromSeconds(15), "status", "--porcelain", "--untracked-files=no").Text)
            .Select(l => l.Length > 3 ? l[3..].Trim() : l.Trim()).ToList();
        var kind = (ahead, behind) switch
        {
            (0, 0) => Kind.UpToDate,
            ( > 0, 0) => Kind.Ahead,
            (0, _) => changed.Count > 0 ? Kind.OwnChanges : Kind.Behind,
            _ => Kind.Diverged,
        };
        var words = kind switch
        {
            Kind.UpToDate => changed.Count > 0 ? $"up to date with GitHub; {changed.Count} file(s) changed here are not on GitHub" : "up to date with GitHub",
            Kind.Behind => $"{behind} update(s) on GitHub",
            Kind.Ahead => $"this copy is {ahead} commit(s) ahead of GitHub (not pushed yet)",
            Kind.OwnChanges => $"{behind} update(s) on GitHub, but this copy changed {string.Join(", ", changed.Take(3))}" + (changed.Count > 3 ? ", ..." : ""),
            _ => $"this copy and GitHub went different ways ({ahead} here, {behind} there)",
        };
        return new State(kind, behind, ahead, head, incoming, changed, words);
    }

    /// <summary>The programs other than the app itself running from the app's folder (the agent's tools, PoE2PriceTool.Mcp.exe, from a Claude Code the
    /// user opened): a build cannot copy over them, so an update waits until they are closed.
    /// Round 147 - the app's own processes are not others. Dillon 12-31 23:14 UTC: "my friend has a seperate app for updating and the button doesnt do
    /// anything what is going on with that". VERIFIED 12-31 (the processes on his PC): the app starts its assistant's Claude Code by itself about 20 s
    /// after it opens (T86, AgentMode.StartClaudeWithAppAsync) and that Claude Code runs PoE2PriceTool.Mcp.exe from the app's folder all session, so
    /// in a git copy with Claude Code signed in every press stopped at "Close Claude" - a Claude the user cannot close. Those processes are the app's
    /// children (claude.exe's parent is the app, the relay's is claude.exe) and end with it (AgentJob, kill on close); pull-update.ps1 waits for them.
    /// CLAUDE-CHOICE(update-own-children-skipped): a program from the folder started by the app itself, directly or through programs still running, is
    /// left out | IMPLIES: a Claude Code the user opened with the app's tools still stops the update (its parent is not the app); a process whose
    /// line back to the app cannot be read (another user's, or a parent that has ended) still counts.</summary>
    public static IReadOnlyList<string> OthersRunningFrom(string folder, int ownPid)
    {
        var list = new List<string>();
        var root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        Dictionary<int, int>? parents = null;
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == ownPid) continue;
                var path = p.MainModule?.FileName;
                if (path == null || !path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                parents ??= ParentIds();
                if (StartedBy(p.Id, p.StartTime, ownPid, parents)) continue;
                list.Add(Path.GetFileName(path));
            }
            catch (Exception) { /* another user's or a protected process: not ours */ }
            finally { p.Dispose(); }
        }
        return list;
    }

    /// <summary>Whether the process was started by <paramref name="ancestor"/>, directly or through processes still running. Each step's parent must
    /// have started before its child: an id left by a process that has ended can be taken by a later one.</summary>
    public static bool StartedBy(int pid, DateTime start, int ancestor, IReadOnlyDictionary<int, int> parents)
    {
        var seen = new HashSet<int>();
        while (seen.Add(pid) && parents.TryGetValue(pid, out var parent) && parent > 0)
        {
            if (StartOf(parent) is not { } parentStart || parentStart > start) return false;
            if (parent == ancestor) return true;
            (pid, start) = (parent, parentStart);
        }
        return false;
    }

    static DateTime? StartOf(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.StartTime;
        }
        catch (Exception) { return null; } // ended, or not ours to read
    }

    /// <summary>Every running process's parent id, from one Windows process snapshot (Toolhelp32); empty when Windows gives none.</summary>
    public static Dictionary<int, int> ParentIds()
    {
        var map = new Dictionary<int, int>();
        if (!OperatingSystem.IsWindows()) return map;
        var snap = CreateToolhelp32Snapshot(SnapProcess, 0);
        if (snap == InvalidHandle) return map;
        try
        {
            var entry = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>() };
            for (var ok = Process32First(snap, ref entry); ok; ok = Process32Next(snap, ref entry))
                map[(int)entry.ProcessId] = (int)entry.ParentProcessId;
        }
        finally { CloseHandle(snap); }
        return map;
    }

    const uint SnapProcess = 0x2; // TH32CS_SNAPPROCESS
    static readonly IntPtr InvalidHandle = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ProcessEntry32
    {
        public uint Size, Usage, ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId, Threads, ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool Process32First(IntPtr snap, ref ProcessEntry32 entry);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool Process32Next(IntPtr snap, ref ProcessEntry32 entry);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr handle);

    static List<string> Lines(string text) => [.. text.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0)];

    static string LastLine(string text) => Lines(text).LastOrDefault()?.Trim() ?? "no answer";

    static (int Code, string Text) Git(string repo, TimeSpan timeout, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo("git") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = repo };
            psi.ArgumentList.Add("-C");
            psi.ArgumentList.Add(repo);
            foreach (var a in args) psi.ArgumentList.Add(a);
            // git asks nothing on the screen: a sign-in prompt would wait for ever behind a window that has none.
            psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
            using var p = Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeout))
            {
                try { p.Kill(true); } catch (Exception) { }
                return (-1, "git took longer than " + (int)timeout.TotalSeconds + " s");
            }
            p.WaitForExit();
            return (p.ExitCode, output.Result + error.Result);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return (-1, ex.Message);
        }
    }
}
