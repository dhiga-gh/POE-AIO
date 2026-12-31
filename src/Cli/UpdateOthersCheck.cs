using System.Diagnostics;
using PoE2PriceTool.Updates;

/// <summary>
/// Round 147: the Update button's "programs still running from the app's folder" leaves out the app's own children (GitUpdates.OthersRunningFrom).
/// Dillon 12-31 23:14 UTC: "my friend has a seperate app for updating and the button doesnt do anything what is going on with that".
///   update-others-check <scratch folder> - copies Windows' ping.exe into the folder and starts it three ways, each pinging this PC only (127.0.0.1):
///     as this program's child and as its grandchild (both left out), and through a PowerShell that ends at once (its parent gone: counted);
///     each case also says what the rule before round 147 (the folder alone) listed. Every ping it started is ended at the end.
///   update-others-check --app <app folder> <app pid> - reads only: the programs from a running app's folder as the button sees them, old rule and new.
/// </summary>
static class UpdateOthersCheck
{
    public static int Run(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--app" && int.TryParse(args[2], out var appPid)) return Live(args[1], appPid);
        if (args.Length < 1) { Console.Error.WriteLine("usage: update-others-check <scratch folder> | --app <app folder> <app pid>"); return 2; }
        var folder = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(folder);
        var ping = Path.Combine(folder, "ping.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), ping, overwrite: true);
        var own = Environment.ProcessId;
        var bad = 0;
        void Check(string what, bool ok) { if (!ok) bad++; Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what}"); }
        var started = new List<int>();
        try
        {
            // A: this program's child.
            using (var child = Start(ping, "-n 60 127.0.0.1"))
            {
                started.Add(child.Id);
                Thread.Sleep(500);
                Report("A child", folder, own, out var now, out var old);
                Check($"A: a child of the app is left out (listed: {Words(now)}; the old rule listed: {Words(old)})", now.Count == 0 && old.Count == 1);
                child.Kill(entireProcessTree: true);
                child.WaitForExit(5000);
            }
            // B: a grandchild, through cmd.exe.
            using (var cmd = Start(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c \"\"{ping}\" -n 60 127.0.0.1\""))
            {
                started.Add(cmd.Id);
                Thread.Sleep(800);
                Report("B grandchild", folder, own, out var now, out var old);
                Check($"B: a grandchild (app, cmd.exe, ping.exe) is left out (listed: {Words(now)}; the old rule listed: {Words(old)})", now.Count == 0 && old.Count == 1);
                cmd.Kill(entireProcessTree: true);
                cmd.WaitForExit(5000);
            }
            // C: started by a PowerShell that has ended - the line back to the app is broken, as for a Claude Code the user opened himself.
            using (var ps = Start("powershell.exe", $"-NoProfile -Command \"Start-Process -WindowStyle Hidden -FilePath '{ping}' -ArgumentList '-n','60','127.0.0.1'\""))
            {
                started.Add(ps.Id);
                ps.WaitForExit(15000);
            }
            Thread.Sleep(500);
            Report("C not ours", folder, own, out var nowC, out var oldC);
            Check($"C: a program from the folder the app did not start still counts (listed: {Words(nowC)}; the old rule listed: {Words(oldC)})", nowC.Count == 1 && oldC.Count == 1);
        }
        finally
        {
            // Every ping.exe from the scratch folder: only this check starts programs there.
            foreach (var p in Process.GetProcessesByName("ping"))
            {
                try { if (string.Equals(p.MainModule?.FileName, ping, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } }
                catch (Exception) { }
                finally { p.Dispose(); }
            }
        }
        Console.WriteLine(bad == 0 ? "UPDATE OTHERS CHECK: all OK" : $"UPDATE OTHERS CHECK: {bad} WRONG");
        return bad == 0 ? 0 : 1;
    }

    static int Live(string folder, int appPid)
    {
        Report("the app", Path.GetFullPath(folder), appPid, out var now, out var old);
        Console.WriteLine($"programs from {folder} that stop the Update button of the app (pid {appPid}): {Words(now)}");
        Console.WriteLine($"the rule before round 147 listed: {Words(old)}");
        return 0;
    }

    static Process Start(string file, string arguments) =>
        Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true })!;

    /// <summary>The new rule (GitUpdates.OthersRunningFrom) and the old one (every program from the folder but the app itself).</summary>
    static void Report(string what, string folder, int ownPid, out IReadOnlyList<string> now, out List<string> old)
    {
        now = GitUpdates.OthersRunningFrom(folder, ownPid);
        old = [];
        var root = folder.TrimEnd('\\') + "\\";
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id != ownPid && p.MainModule?.FileName is { } path && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) old.Add(Path.GetFileName(path));
            }
            catch (Exception) { }
            finally { p.Dispose(); }
        }
    }

    static string Words(IReadOnlyList<string> names) => names.Count == 0 ? "none" : string.Join(", ", names);
}
