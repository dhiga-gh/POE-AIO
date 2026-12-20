using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;

namespace PoE2PriceTool.App.Agent;

/// <summary>
/// T's ask for his words of 12-07 20:07 UTC: "was there any work on the mcp delay? basically after the agent decides to do it it just takes a little bit
/// to actually change the page which I feel like it shouldnt". Each tool call's steps, one log line each:
/// - Claude Code's tool_use event read from its stream (ClaudeAgent) to the request on the app's pipe (AgentPipe) - Claude Code's own step and the
///   relay's (the relay says how long it waited for a free place on the pipe);
/// - the tool's work (the request to its answer: the window's thread included);
/// - the reply sent back to the relay;
/// - the page drawn: the first frame the window renders after the answer.
/// CLAUDE-CHOICE(agent-tool-timing): every tool call writes this line to his log (Detail), in his app too | IMPLIES: his next test shows where the
/// seconds between "it decided" and "the page changed" go; one short log line per tool call, nothing else changes.
/// THREADS: any; the drawn step's handler runs on the window's thread.
/// </summary>
public static class AgentToolTiming
{
    static readonly object Gate = new();
    static readonly List<(string Name, long At)> Seen = [];

    /// <summary>Claude Code's stream named a tool call (its tool_use event read).</summary>
    public static void SeenInStream(string tool)
    {
        lock (Gate)
        {
            Seen.Add((tool, Stopwatch.GetTimestamp()));
            if (Seen.Count > 32) Seen.RemoveAt(0);
        }
    }

    /// <summary>The oldest tool_use of this tool seen in the last minute (taken), or null (a call not from the stream: the check's direct calls).</summary>
    static long? TakeSeen(string tool)
    {
        lock (Gate)
        {
            var at = Seen.FindIndex(s => s.Name == tool && Stopwatch.GetElapsedTime(s.At) < TimeSpan.FromMinutes(1));
            if (at < 0) return null;
            var seen = Seen[at].At;
            Seen.RemoveAt(at);
            return seen;
        }
    }

    /// <summary>
    /// One call's line: <paramref name="came"/> the request read on the pipe, <paramref name="answered"/> the tool's answer, <paramref name="sent"/> the
    /// reply flushed (Stopwatch timestamps); the line is written at the first frame drawn after the answer (or 2 s later at most).
    /// </summary>
    public static void Log(string tool, TimeSpan waited, long came, long answered, long sent, Dispatcher? ui)
    {
        var seen = TakeSeen(tool);
        static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;
        void Write(long? drawn)
        {
            var line = $"Agent tool timing (agent-tool-timing): {tool} - " +
                       (seen is { } s ? $"Claude Code's tool_use to the app's pipe {Ms(s, came):0} ms (the relay waited {waited.TotalMilliseconds:0} ms of it), " : "not from Claude Code's stream, ") +
                       $"the tool's work {Ms(came, answered):0} ms, the reply sent {Ms(answered, sent):0} ms, " +
                       (drawn is { } d ? $"the page drawn {Ms(answered, d):0} ms after the answer" : "no frame drawn within 2 s of the answer") +
                       (seen is { } s2 && drawn is { } d2 ? $"; tool_use to drawn {Ms(s2, d2):0} ms" : "");
            PoE2PriceTool.Log.Detail(line);
            LastForCheck = line;
        }
        if (ui is null)
        {
            Write(null);
            return;
        }
        ui.BeginInvoke(DispatcherPriority.Send, () =>
        {
            var done = false;
            EventHandler? drawn = null;
            var timer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Normal, (t, _) =>
            {
                ((DispatcherTimer)t!).Stop();
                if (done) return;
                done = true;
                CompositionTarget.Rendering -= drawn;
                Write(null);
            }, ui);
            drawn = (_, _) =>
            {
                CompositionTarget.Rendering -= drawn;
                timer.Stop();
                if (done) return;
                done = true;
                Write(Stopwatch.GetTimestamp());
            };
            CompositionTarget.Rendering += drawn;
            timer.Start();
        });
    }

    /// <summary>Claude's check runs only: the last line written.</summary>
    internal static string? LastForCheck { get; private set; }
}
